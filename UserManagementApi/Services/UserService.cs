using UserManagementApi.Models;
using UserManagementApi.DTOs;
using UserManagementApi.Repositories;

namespace UserManagementApi.Services;

public class UserService
{
    private readonly IUserRepository _repository;
    private readonly JwtTokenGenerator _jwtTokenGenerator;

    public UserService(IUserRepository repository, JwtTokenGenerator jwtTokenGenerator)
    {
        _repository = repository;
        _jwtTokenGenerator = jwtTokenGenerator;
    }
    // Validation method for user fields
    public static string? ValidateUserFields(string? username, string? email, int age)
    {
        if(string.IsNullOrWhiteSpace(username) || username.Length is < 3)
        {
            return "Username must be at least 3 characters.";
        }

        if(string.IsNullOrWhiteSpace(email) || !email.Contains('@') || !email.Contains('.'))
        {
            return "Invalid email address!";
        }

        if(age < 18)
        {
            return "User must be 18 or above!";
        }

        return null;
    }

    public async Task<Result<UserResponse>> RegisterAsync(RegisterUserRequest request, CancellationToken ct = default)
    {
        var validationError = ValidateUserFields(request.Username, request.Email, request.Age);

        if (validationError is not null)
        {
            return Result<UserResponse>.Failure(validationError, ErrorType.Validation);
        }

        if(await _repository.EmailExistsAsync(request.Email!, ct))
        {
            return Result<UserResponse>.Failure("A user with this email already exists!", ErrorType.Conflict);
        }

        if(string.IsNullOrWhiteSpace(request.Password) || request.Password.Length < 8)
        {
            return Result<UserResponse>.Failure("Password must be at least 8 characters long.", ErrorType.Validation);
        }

        string passwordHash = BCrypt.Net.BCrypt.HashPassword(request.Password);

        var newUser = new User(
            Guid.NewGuid(),
            DateTimeOffset.UtcNow,
            request.Username!,
            request.Email!,
            request.Age,
            passwordHash
        );

        bool created = await _repository.AddAsync(newUser, ct);

        if (!created)
        {
            return Result<UserResponse>.Failure("A user with this email already exists!", ErrorType.Conflict);
        }

        return Result<UserResponse>.Success(UserResponse.FromUser(newUser));
    }

    public async Task<Result<UserResponse>> GetByIdAsync(Guid id, CancellationToken ct = default)
    {
        var user = await _repository.GetByIdAsync(id, ct);

        if (user is null)
        {
            return Result<UserResponse>.Failure($"User with ID '{id}' was not found.", ErrorType.NotFound);
        }

        return Result<UserResponse>.Success(UserResponse.FromUser(user));
    }
    
    public async Task<PagedResponse<UserResponse>> GetAllAsync(int page = 1, int pageSize = 10, string? search = null, CancellationToken ct = default)
    {
        int safePage = Math.Max(page, 1);
        int safePageSize = Math.Clamp(pageSize, 1, 100);

        var (users, totalCount) = await _repository.GetAllAsync(safePage, safePageSize, search, ct);
        var dtos = users.Select(UserResponse.FromUser).ToList();

        return new PagedResponse<UserResponse>(dtos, safePage, safePageSize, (int)totalCount);          
    }
    public async Task<Result<UserResponse>> UpdateAsync(Guid id, UpdateUserRequest request, CancellationToken ct = default)
    {
        var validationError = ValidateUserFields(request.Username, request.Email, request.Age);
        if(validationError is not null)
        {
            return Result<UserResponse>.Failure(validationError,ErrorType.Validation);
        }

        var existingUser = await _repository.GetByIdAsync(id, ct);
        if(existingUser is null)
        {
            return Result<UserResponse>.Failure($"User with ID '{id}' was not found.", ErrorType.NotFound);
        }

        if(await _repository.EmailExistsForOtherUserAsync(request.Email!, id, ct))
        {
            return Result<UserResponse>.Failure("Another user with this email already exists!", ErrorType.Conflict);
        }

        existingUser.Update(request.Username!, request.Email!, request.Age);
        bool updated =await _repository.UpdateAsync(existingUser, ct);

        if (!updated)
        {
            return Result<UserResponse>.Failure("Another User with this email already exists!", ErrorType.Conflict);
        }

        return Result<UserResponse>.Success(UserResponse.FromUser(existingUser));
    }
    public async Task<Result<bool>> DeleteAsync(Guid id, CancellationToken ct = default)
    {
        bool isDeleted = await _repository.DeleteAsync(id, ct);

        if (!isDeleted)
        {
            return Result<bool>.Failure($"User with ID '{id}' was not found.",ErrorType.NotFound);
        }

        return Result<bool>.Success(true);
    }
    //Auth
    public async Task<Result<AuthResponse>> LoginAsync(LoginRequest request, CancellationToken ct = default)
    {
        if(string.IsNullOrWhiteSpace(request.Email) || string.IsNullOrWhiteSpace(request.Password))
        {
            return Result<AuthResponse>.Failure("Email and Password are required.", ErrorType.Validation);
        }

        var user = await _repository.GetByEmailAsync(request.Email, ct);

        if(user is null || !BCrypt.Net.BCrypt.Verify(request.Password, user.PasswordHash))
        {
            return Result<AuthResponse>.Failure("Invalid email or password.", ErrorType.Validation);
        }

        // Generate JWT token
        var (token, expiresAt) = _jwtTokenGenerator.GenerateToken(user);    
        var authResponse = new AuthResponse(token, expiresAt, UserResponse.FromUser(user));
        return Result<AuthResponse>.Success(authResponse);
    }
}