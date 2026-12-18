using Npgsql;
using UserManagementApi.DTOs;
using UserManagementApi.Models;
using UserManagementApi.Repositories;
using UserManagementApi.Services;
using UserManagementApi.Middleware;
using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi;

var builder = WebApplication.CreateBuilder(args);

// 1. Swagger / OpenAPI
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(options =>
{
    options.SwaggerDoc("v1", new OpenApiInfo
    {
        Title = "UserManagementApi",
        Version = "v1"
    });

    options.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
    {
        Name = "Authorization",
        Type = SecuritySchemeType.Http,
        Scheme = "Bearer",
        BearerFormat = "JWT",
        In = ParameterLocation.Header,
        Description = "Paste your JWT access token below (without the 'Bearer ' prefix)."
    });

    options.AddSecurityRequirement(document => new OpenApiSecurityRequirement
    {
        [new OpenApiSecuritySchemeReference("Bearer", document)] = []
    });
});

// 2. Database Connection String
var connectionString = builder.Configuration.GetConnectionString("DefaultConnection")
    ?? throw new InvalidOperationException("Connection string 'DefaultConnection' not found.");

// 3. Register Services & Dependencies
// Singleton: One connection pool shared globally across all HTTP requests
builder.Services.AddSingleton(sp => NpgsqlDataSource.Create(connectionString));
builder.Services.AddExceptionHandler<GlobalExceptionHandler>();//This tells ASP.NET Core: "Whenever any class asks for an IExceptionHandler, instantiate a GlobalExceptionHandler."
builder.Services.AddProblemDetails();

// Scoped: Created once per incoming HTTP request
builder.Services.AddScoped<IUserRepository, PostgresUserRepository>();//This tells ASP.NET Core: "Whenever any class asks for an IUserRepository, instantiate a PostgresUserRepository."
builder.Services.AddScoped<JwtTokenGenerator>();//This tells ASP.NET Core: "Whenever any class asks for a JwtTokenGenerator, instantiate a JwtTokenGenerator."
builder.Services.AddScoped<UserService>();//When an HTTP request arrives at your API endpoint requiring UserService:The DI container inspects UserService's constructor and sees: UserService(IUserRepository repository).It checks its service registry: "Who implements IUserRepository?" $\rightarrow$ Answer: PostgresUserRepository.

var jwtKey = builder.Configuration["Jwt:Key"] ?? throw new InvalidOperationException("JWT key not found in configuration.");

builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
       options.TokenValidationParameters = new TokenValidationParameters
        {
           ValidateIssuer = true,
           ValidIssuer = builder.Configuration["Jwt:Issuer"] ?? "UserManagementApi",

           ValidateAudience = true,
           ValidAudience = builder.Configuration["Jwt:Audience"] ?? "UserManagementApiClients",
           
           ValidateIssuerSigningKey = true,
           IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtKey)),

           ValidateLifetime = true,
           ClockSkew = TimeSpan.FromSeconds(30) //This allows for a 30-second clock skew when validating the token's expiration time.
        }; 
    });

builder.Services.AddAuthorization();

var app = builder.Build();

//Middleware Pipeline
app.UseExceptionHandler(); //This tells ASP.NET Core: "Whenever an unhandled exception occurs, invoke the registered IExceptionHandler (GlobalExceptionHandler) to handle it."
app.UseAuthentication(); //This tells ASP.NET Core: "Whenever an incoming HTTP request arrives, check for the presence of a JWT token in the Authorization header and validate it."
app.UseAuthorization(); //This tells ASP.NET Core: "Whenever an incoming HTTP request arrives, check if the user is authorized to access the requested resource based on their claims and roles."

// 4. HTTP Middleware Pipeline
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

// 5. HTTP Endpoints (APIs)
app.MapPost("/api/users", async (RegisterUserRequest request, UserService userService, CancellationToken ct = default) =>
{
    var result = await userService.RegisterAsync(request, ct);

    if (!result.IsSuccess)
    {
        return result.ErrorType == ErrorType.Conflict
        ? Results.Conflict(new {error = result.Error})
        : Results.BadRequest(new{error = result.Error});
    }

    return Results.Created($"/api/users/{result.Value!.Id}", result.Value);
})
.WithName("RegisterUser");

app.MapPost("/api/users/login", async (LoginRequest request, UserService userService, CancellationToken ct = default) =>
{
    var result = await userService.LoginAsync(request, ct);

    if (!result.IsSuccess)
    {
        return Results.Unauthorized();
    }

    return Results.Ok(result.Value);
})
.WithName("LoginUser");

app.MapPut("/api/users/{id:guid}", async (Guid id, UpdateUserRequest request, UserService userService, CancellationToken ct = default) =>
{
    var result = await userService.UpdateAsync(id, request, ct);

    if (!result.IsSuccess)
    {
        return result.ErrorType switch
        {
            ErrorType.NotFound => Results.NotFound(new { error = result.Error }),
            ErrorType.Conflict => Results.Conflict(new { error = result.Error }),
            _ => Results.BadRequest(new { error = result.Error })
        };
    }

    return Results.Ok(result.Value);
})
.WithName("UpdateUser")
.RequireAuthorization();

app.MapGet("/api/users/{id:guid}", async (Guid id, UserService userService, CancellationToken ct = default) =>
{
    var result = await userService.GetByIdAsync(id, ct);

    if (!result.IsSuccess)
    {
        return Results.NotFound(new { error = result.Error });
    }

    return Results.Ok(result.Value);
})
.WithName("GetUserById")
.RequireAuthorization(); //This tells ASP.NET Core: "This endpoint requires the user to be authorized (i.e., have the necessary claims and roles) before they can access it."

app.MapGet("/api/users/", async (
    UserService userService,
    int page = 1,
    int pageSize = 10,
    string? search = null,
    CancellationToken ct = default) =>
    {
    var pagedUsers = await userService.GetAllAsync(page, pageSize, search, ct);

    return Results.Ok(pagedUsers);
    }
)
.WithName("GetAllUsers")
.RequireAuthorization();

app.MapDelete("/api/users/{id:guid}", async (Guid id, UserService userService, CancellationToken ct = default) =>
{
    var result = await userService.DeleteAsync(id, ct);

    if (!result.IsSuccess)
    {
        return Results.NotFound(new{error= result.Error});
    }

    return Results.NoContent();
})
.WithName("DeleteUser")
.RequireAuthorization(policy => policy.RequireRole("Admin")); //This tells ASP.NET Core: "This endpoint requires the user to have the 'Admin' role in order to access it."

app.Run();

public partial class Program { } //This is a partial class declaration for the Program class. It allows the class to be split across multiple files, enabling better organization and separation of concerns in larger applications.