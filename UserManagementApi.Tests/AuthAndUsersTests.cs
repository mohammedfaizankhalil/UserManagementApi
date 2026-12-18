using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Npgsql;
using UserManagementApi.DTOs;

namespace UserManagementApi.Tests;

public class AuthAndUsersTests : IClassFixture<ApiFactory>
{
    private readonly ApiFactory _factory;
    private readonly HttpClient _client;

    public AuthAndUsersTests(ApiFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
    }

    [Fact]
    public async Task GetUsers_WithoutToken_ReturnsUnauthorized()
    {
        var response = await _client.GetAsync("/api/users");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task RegisterAndLogin_ValidUser_ReturnsTokenWithoutPasswordHash()
    {
        var email = $"user_{Guid.NewGuid():N}@example.com";
        var register = new RegisterUserRequest("Test User", email, 25, "StrongPass123!");

        var regResponse = await _client.PostAsJsonAsync("/api/users", register);
        Assert.Equal(HttpStatusCode.Created, regResponse.StatusCode);

        var rawJson = await regResponse.Content.ReadAsStringAsync();
        Assert.DoesNotContain("passwordHash", rawJson, StringComparison.OrdinalIgnoreCase);

        var loginResponse = await _client.PostAsJsonAsync("/api/users/login", new LoginRequest(email, "StrongPass123!"));
        Assert.Equal(HttpStatusCode.OK, loginResponse.StatusCode);

        var auth = await loginResponse.Content.ReadFromJsonAsync<AuthResponse>();
        Assert.NotNull(auth);
        Assert.False(string.IsNullOrWhiteSpace(auth.AccessToken));
        Assert.Equal("User", auth.User.Role);
    }

    [Fact]
    public async Task DeleteUser_AsRegularUser_ReturnsForbidden_AsAdmin_ReturnsNoContent()
    {
        var targetEmail = $"target_{Guid.NewGuid():N}@example.com";
        var userEmail = $"caller_{Guid.NewGuid():N}@example.com";

        var targetRes = await _client.PostAsJsonAsync("/api/users", new RegisterUserRequest("Target", targetEmail, 22, "Pass12345!"));
        var target = await targetRes.Content.ReadFromJsonAsync<UserResponse>();
        Assert.NotNull(target);

        await _client.PostAsJsonAsync("/api/users", new RegisterUserRequest("Caller", userEmail, 24, "Pass12345!"));
        var userLogin = await _client.PostAsJsonAsync("/api/users/login", new LoginRequest(userEmail, "Pass12345!"));
        var userAuth = await userLogin.Content.ReadFromJsonAsync<AuthResponse>();

        // Regular User -> 403 Forbidden
        _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", userAuth!.AccessToken);
        var forbiddenRes = await _client.DeleteAsync($"/api/users/{target.Id}");
        var wwwAuth = forbiddenRes.Headers.WwwAuthenticate.ToString();
        Assert.True(
            forbiddenRes.StatusCode == HttpStatusCode.Forbidden,
            $"Expected 403 Forbidden, got {(int)forbiddenRes.StatusCode} {forbiddenRes.StatusCode}. WWW-Authenticate: {wwwAuth}"
        );

        // Promote caller to Admin directly in the test DB
        await using (var conn = new NpgsqlConnection(_factory.ConnectionString))
        {
            await conn.OpenAsync();
            await using var cmd = new NpgsqlCommand("UPDATE app_users SET role = 'Admin' WHERE id = @id;", conn);
            cmd.Parameters.AddWithValue("@id", userAuth.User.Id);
            await cmd.ExecuteNonQueryAsync();
        }

        // Clear old token before fresh login to get Admin JWT -> 204 No Content
        _client.DefaultRequestHeaders.Authorization = null;
        var adminLogin = await _client.PostAsJsonAsync("/api/users/login", new LoginRequest(userEmail, "Pass12345!"));
        var adminAuth = await adminLogin.Content.ReadFromJsonAsync<AuthResponse>();

        _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminAuth!.AccessToken);
        var deleteRes = await _client.DeleteAsync($"/api/users/{target.Id}");
        Assert.Equal(HttpStatusCode.NoContent, deleteRes.StatusCode);
    }
}