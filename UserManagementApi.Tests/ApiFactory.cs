using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Npgsql;
using Testcontainers.PostgreSql;

namespace UserManagementApi.Tests;

public class ApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder()
        .WithImage("postgres:16-alpine")
        .WithDatabase("test_db")
        .WithUsername("postgres")
        .WithPassword("postgres")
        .Build();

    public string ConnectionString => _postgres.GetConnectionString();

    public async Task InitializeAsync()
    {
        await _postgres.StartAsync();

        await using var conn = new NpgsqlConnection(ConnectionString);
        await conn.OpenAsync();

        const string schemaSql = """
            CREATE TABLE IF NOT EXISTS app_users (
                id UUID PRIMARY KEY,
                username VARCHAR(100) NOT NULL,
                email VARCHAR(255) NOT NULL,
                age INT NOT NULL,
                created_at TIMESTAMPTZ NOT NULL,
                password_hash TEXT NOT NULL,
                role VARCHAR(20) NOT NULL DEFAULT 'User'
            );

            CREATE UNIQUE INDEX IF NOT EXISTS ux_app_users_email_lower
                ON app_users (LOWER(email));
            """;

        await using var cmd = new NpgsqlCommand(schemaSql, conn);
        await cmd.ExecuteNonQueryAsync();
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("ConnectionStrings:DefaultConnection", ConnectionString);
        builder.UseSetting("Jwt:Key", "IntegrationTestSigningKey_MustBeAtLeast32CharsLong!");
        builder.UseSetting("Jwt:Issuer", "UserManagementApi");
        builder.UseSetting("Jwt:Audience", "UserManagementApiClients");
        builder.UseSetting("Jwt:ExpiresInMinutes", "60");
    }

    public new async Task DisposeAsync()
    {
        await _postgres.DisposeAsync();
    }
}

