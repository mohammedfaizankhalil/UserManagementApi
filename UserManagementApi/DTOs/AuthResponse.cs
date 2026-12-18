namespace UserManagementApi.DTOs;
public record AuthResponse(string AccessToken, DateTimeOffset ExpiresAt, UserResponse User);