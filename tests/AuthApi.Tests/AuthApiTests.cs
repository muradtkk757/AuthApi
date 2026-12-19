using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using AuthApi.Data;
using AuthApi.DTOs;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AuthApi.Tests;

public sealed class AuthApiTests(CustomWebApplicationFactory factory) : IClassFixture<CustomWebApplicationFactory>
{
    private readonly HttpClient _client = factory.CreateClient();

    private static string UniqueEmail(string prefix = "user") =>
        $"{prefix}.{Guid.NewGuid():N}@example.com";

    private async Task<AuthResponse> RegisterUserAsync(
        string? fullName = null,
        string? email = null,
        string password = "StrongPassword123!")
    {
        var request = new RegisterRequest
        {
            FullName = fullName ?? "Test User",
            Email = email ?? UniqueEmail(),
            Password = password
        };

        var response = await _client.PostAsJsonAsync("/api/auth/register", request);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        var auth = await response.Content.ReadFromJsonAsync<AuthResponse>();
        Assert.NotNull(auth);
        return auth;
    }

    [Fact]
    public async Task Health_ReturnsOk()
    {
        var response = await _client.GetAsync("/health");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var payload = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Healthy", payload.GetProperty("status").GetString());
    }

    [Fact]
    public async Task Register_WithValidData_ReturnsCreatedWithTokensAndHashesPassword()
    {
        var rawPassword = "SuperSecretPassword1!";
        var email = UniqueEmail("register");
        var request = new RegisterRequest
        {
            FullName = "  Ada Lovelace  ",
            Email = $"  {email.ToUpperInvariant()}  ",
            Password = rawPassword
        };

        var response = await _client.PostAsJsonAsync("/api/auth/register", request);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        var rawJson = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("passwordHash", rawJson, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(rawPassword, rawJson, StringComparison.Ordinal);

        var auth = JsonSerializer.Deserialize<AuthResponse>(rawJson, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Assert.NotNull(auth);
        Assert.Equal("Bearer", auth.TokenType);
        Assert.False(string.IsNullOrWhiteSpace(auth.AccessToken));
        Assert.False(string.IsNullOrWhiteSpace(auth.RefreshToken));
        Assert.Equal("Ada Lovelace", auth.User.FullName);
        Assert.Equal(email, auth.User.Email);

        using var scope = factory.Services.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var storedUser = await dbContext.Users.SingleAsync(u => u.Id == auth.User.Id);
        Assert.NotEqual(rawPassword, storedUser.PasswordHash);
        Assert.True(BCrypt.Net.BCrypt.Verify(rawPassword, storedUser.PasswordHash));

        var storedToken = await dbContext.RefreshTokens.SingleAsync(t => t.UserId == auth.User.Id);
        Assert.NotEqual(auth.RefreshToken, storedToken.TokenHash);
        Assert.Equal(64, storedToken.TokenHash.Length);
    }

    [Fact]
    public async Task Register_WithDuplicateEmail_CaseInsensitive_ReturnsConflict()
    {
        var email = UniqueEmail("dup");
        await RegisterUserAsync(email: email);

        var duplicateRequest = new RegisterRequest
        {
            FullName = "Another User",
            Email = email.ToUpperInvariant(),
            Password = "StrongPassword123!"
        };

        var response = await _client.PostAsJsonAsync("/api/auth/register", duplicateRequest);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task Register_WithInvalidInput_ReturnsBadRequest()
    {
        var invalidRequest = new RegisterRequest
        {
            FullName = "A",
            Email = "not-an-email",
            Password = "short"
        };

        var response = await _client.PostAsJsonAsync("/api/auth/register", invalidRequest);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Login_WithValidCredentials_ReturnsOkWithTokens()
    {
        var email = UniqueEmail("login");
        var password = "ValidPassword123!";
        await RegisterUserAsync(email: email, password: password);

        var response = await _client.PostAsJsonAsync("/api/auth/login", new LoginRequest
        {
            Email = email.ToUpperInvariant(),
            Password = password
        });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var auth = await response.Content.ReadFromJsonAsync<AuthResponse>();
        Assert.NotNull(auth);
        Assert.Equal("Bearer", auth.TokenType);
        Assert.False(string.IsNullOrWhiteSpace(auth.AccessToken));
        Assert.False(string.IsNullOrWhiteSpace(auth.RefreshToken));
        Assert.Equal(email, auth.User.Email);
    }

    [Fact]
    public async Task Login_WithWrongPassword_AndUnknownEmail_ReturnUniformUnauthorized()
    {
        var email = UniqueEmail("uniform");
        await RegisterUserAsync(email: email, password: "CorrectPassword123!");

        var wrongPasswordResponse = await _client.PostAsJsonAsync("/api/auth/login", new LoginRequest
        {
            Email = email,
            Password = "WrongPassword123!"
        });
        var unknownEmailResponse = await _client.PostAsJsonAsync("/api/auth/login", new LoginRequest
        {
            Email = UniqueEmail("missing"),
            Password = "WrongPassword123!"
        });

        Assert.Equal(HttpStatusCode.Unauthorized, wrongPasswordResponse.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, unknownEmailResponse.StatusCode);

        var wrongPasswordProblem = await wrongPasswordResponse.Content.ReadFromJsonAsync<ProblemDetails>();
        var unknownEmailProblem = await unknownEmailResponse.Content.ReadFromJsonAsync<ProblemDetails>();

        Assert.NotNull(wrongPasswordProblem);
        Assert.NotNull(unknownEmailProblem);
        Assert.Equal(wrongPasswordProblem.Detail, unknownEmailProblem.Detail);
    }

    [Fact]
    public async Task GetMe_WithoutToken_ReturnsUnauthorized()
    {
        var response = await _client.GetAsync("/api/users/me");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task GetMe_WithInvalidToken_ReturnsUnauthorized()
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/users/me");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "invalid.jwt.token");

        var response = await _client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task GetMe_WithValidToken_ReturnsCurrentUserProfile()
    {
        var auth = await RegisterUserAsync(fullName: "Grace Hopper");

        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/users/me");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", auth.AccessToken);

        var response = await _client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var profile = await response.Content.ReadFromJsonAsync<UserProfileResponse>();
        Assert.NotNull(profile);
        Assert.Equal(auth.User.Id, profile.Id);
        Assert.Equal("Grace Hopper", profile.FullName);
        Assert.Equal(auth.User.Email, profile.Email);
    }

    [Fact]
    public async Task PatchMe_WithValidToken_UpdatesFullName()
    {
        var auth = await RegisterUserAsync(fullName: "Initial Name");

        using var patchRequest = new HttpRequestMessage(HttpMethod.Patch, "/api/users/me")
        {
            Content = JsonContent.Create(new UpdateProfileRequest { FullName = "  Updated Name  " })
        };
        patchRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", auth.AccessToken);

        var patchResponse = await _client.SendAsync(patchRequest);

        Assert.Equal(HttpStatusCode.OK, patchResponse.StatusCode);

        var updatedProfile = await patchResponse.Content.ReadFromJsonAsync<UserProfileResponse>();
        Assert.NotNull(updatedProfile);
        Assert.Equal("Updated Name", updatedProfile.FullName);
        Assert.True(updatedProfile.UpdatedAtUtc >= auth.User.UpdatedAtUtc);
    }

    [Fact]
    public async Task Refresh_WithValidToken_RotatesRefreshTokenAndIssuesNewTokens()
    {
        var initialAuth = await RegisterUserAsync();

        var refreshResponse = await _client.PostAsJsonAsync("/api/auth/refresh", new RefreshTokenRequest
        {
            RefreshToken = initialAuth.RefreshToken
        });

        Assert.Equal(HttpStatusCode.OK, refreshResponse.StatusCode);

        var rotatedAuth = await refreshResponse.Content.ReadFromJsonAsync<AuthResponse>();
        Assert.NotNull(rotatedAuth);
        Assert.NotEqual(initialAuth.RefreshToken, rotatedAuth.RefreshToken);
        Assert.False(string.IsNullOrWhiteSpace(rotatedAuth.AccessToken));
        Assert.Equal(initialAuth.User.Id, rotatedAuth.User.Id);

        using var meRequest = new HttpRequestMessage(HttpMethod.Get, "/api/users/me");
        meRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", rotatedAuth.AccessToken);
        var meResponse = await _client.SendAsync(meRequest);
        Assert.Equal(HttpStatusCode.OK, meResponse.StatusCode);
    }

    [Fact]
    public async Task Refresh_WithReusedRevokedToken_ReturnsUnauthorizedAndRevokesActiveTokens()
    {
        var initialAuth = await RegisterUserAsync();

        // First rotation succeeds and revokes initialAuth.RefreshToken.
        var firstRefreshResponse = await _client.PostAsJsonAsync("/api/auth/refresh", new RefreshTokenRequest
        {
            RefreshToken = initialAuth.RefreshToken
        });
        Assert.Equal(HttpStatusCode.OK, firstRefreshResponse.StatusCode);
        var rotatedAuth = await firstRefreshResponse.Content.ReadFromJsonAsync<AuthResponse>();
        Assert.NotNull(rotatedAuth);

        // Reusing the revoked initial refresh token triggers reuse detection.
        var reuseResponse = await _client.PostAsJsonAsync("/api/auth/refresh", new RefreshTokenRequest
        {
            RefreshToken = initialAuth.RefreshToken
        });
        Assert.Equal(HttpStatusCode.Unauthorized, reuseResponse.StatusCode);

        // The previously active rotated refresh token must now also be revoked.
        var rotatedAfterReuseResponse = await _client.PostAsJsonAsync("/api/auth/refresh", new RefreshTokenRequest
        {
            RefreshToken = rotatedAuth.RefreshToken
        });
        Assert.Equal(HttpStatusCode.Unauthorized, rotatedAfterReuseResponse.StatusCode);
    }

    [Fact]
    public async Task Logout_RevokesRefreshToken_SubsequentRefreshReturnsUnauthorized()
    {
        var auth = await RegisterUserAsync();

        using var logoutRequest = new HttpRequestMessage(HttpMethod.Post, "/api/auth/logout")
        {
            Content = JsonContent.Create(new LogoutRequest { RefreshToken = auth.RefreshToken })
        };
        logoutRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", auth.AccessToken);

        var logoutResponse = await _client.SendAsync(logoutRequest);
        Assert.Equal(HttpStatusCode.NoContent, logoutResponse.StatusCode);

        var refreshAfterLogoutResponse = await _client.PostAsJsonAsync("/api/auth/refresh", new RefreshTokenRequest
        {
            RefreshToken = auth.RefreshToken
        });
        Assert.Equal(HttpStatusCode.Unauthorized, refreshAfterLogoutResponse.StatusCode);
    }
}
