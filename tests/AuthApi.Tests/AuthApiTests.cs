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
    public async Task DocsEndpoints_OpenApiSwaggerAndScalar_ReturnOk()
    {
        var openApiResponse = await _client.GetAsync("/openapi/v1.json");
        Assert.Equal(HttpStatusCode.OK, openApiResponse.StatusCode);
        var openApiJson = await openApiResponse.Content.ReadAsStringAsync();
        Assert.Contains("User Authentication API", openApiJson, StringComparison.Ordinal);
        Assert.Contains("Bearer", openApiJson, StringComparison.Ordinal);

        using var doc = JsonDocument.Parse(openApiJson);
        var paths = doc.RootElement.GetProperty("paths");

        AssertHasBearerSecurity(paths, "/api/users", "get");
        AssertHasBearerSecurity(paths, "/api/users/{id}", "get");
        AssertHasBearerSecurity(paths, "/api/users/me", "get");
        AssertHasBearerSecurity(paths, "/api/users/me", "patch");
        AssertHasBearerSecurity(paths, "/api/users/me", "delete");
        AssertHasBearerSecurity(paths, "/api/users/me/password", "put");
        AssertHasBearerSecurity(paths, "/api/auth/logout", "post");
        AssertHasBearerSecurity(paths, "/api/auth/logout-all", "post");
        AssertHasBearerSecurity(paths, "/api/auth/sessions", "get");
        Assert.False(paths.GetProperty("/api/auth/register").GetProperty("post").TryGetProperty("security", out _));
        Assert.False(paths.GetProperty("/api/auth/login").GetProperty("post").TryGetProperty("security", out _));

        var swaggerResponse = await _client.GetAsync("/swagger/index.html");
        Assert.Equal(HttpStatusCode.OK, swaggerResponse.StatusCode);

        var scalarResponse = await _client.GetAsync("/scalar/v1");
        Assert.Equal(HttpStatusCode.OK, scalarResponse.StatusCode);
    }

    private static void AssertHasBearerSecurity(JsonElement paths, string path, string method)
    {
        var security = paths.GetProperty(path).GetProperty(method).GetProperty("security");
        Assert.Contains(security.EnumerateArray(), req => req.TryGetProperty("Bearer", out _));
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

    [Fact]
    public async Task GetUsers_ReturnsPaginatedAndFilteredRegisteredUsers()
    {
        var unauthResponse = await _client.GetAsync("/api/users");
        Assert.Equal(HttpStatusCode.Unauthorized, unauthResponse.StatusCode);

        var marker = Guid.NewGuid().ToString("N")[..8];
        var alice = await RegisterUserAsync(fullName: $"Alice {marker}", email: $"alice.{marker}@example.com");
        await RegisterUserAsync(fullName: $"Bob {marker}", email: $"bob.{marker}@example.com");

        using var badPageRequest = new HttpRequestMessage(HttpMethod.Get, "/api/users?page=0&pageSize=10");
        badPageRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", alice.AccessToken);
        var badPageResponse = await _client.SendAsync(badPageRequest);
        Assert.Equal(HttpStatusCode.BadRequest, badPageResponse.StatusCode);

        using var listRequest = new HttpRequestMessage(HttpMethod.Get, $"/api/users?search={marker}&page=1&pageSize=1");
        listRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", alice.AccessToken);
        var listResponse = await _client.SendAsync(listRequest);
        Assert.Equal(HttpStatusCode.OK, listResponse.StatusCode);

        var rawJson = await listResponse.Content.ReadAsStringAsync();
        Assert.DoesNotContain("passwordHash", rawJson, StringComparison.OrdinalIgnoreCase);

        var paged = JsonSerializer.Deserialize<PagedUsersResponse>(rawJson, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Assert.NotNull(paged);
        Assert.Equal(2, paged.TotalCount);
        Assert.Equal(2, paged.TotalPages);
        Assert.Single(paged.Items);
        Assert.NotNull(paged.Items[0].LastLoginAtUtc);
    }

    [Fact]
    public async Task GetUserById_ReturnsUser_AndMissingReturnsNotFound()
    {
        var auth = await RegisterUserAsync(fullName: "Directory User");

        using var getRequest = new HttpRequestMessage(HttpMethod.Get, $"/api/users/{auth.User.Id}");
        getRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", auth.AccessToken);
        var getResponse = await _client.SendAsync(getRequest);
        Assert.Equal(HttpStatusCode.OK, getResponse.StatusCode);

        var profile = await getResponse.Content.ReadFromJsonAsync<UserProfileResponse>();
        Assert.NotNull(profile);
        Assert.Equal(auth.User.Email, profile.Email);

        using var missingRequest = new HttpRequestMessage(HttpMethod.Get, $"/api/users/{Guid.NewGuid()}");
        missingRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", auth.AccessToken);
        var missingResponse = await _client.SendAsync(missingRequest);
        Assert.Equal(HttpStatusCode.NotFound, missingResponse.StatusCode);
    }

    [Fact]
    public async Task ChangePassword_UpdatesPasswordAndRevokesExistingSessions()
    {
        const string oldPassword = "OldPassword123!";
        const string newPassword = "NewPassword456!";
        var auth = await RegisterUserAsync(password: oldPassword);

        // Wrong current password -> 401
        using var wrongRequest = new HttpRequestMessage(HttpMethod.Put, "/api/users/me/password")
        {
            Content = JsonContent.Create(new ChangePasswordRequest
            {
                CurrentPassword = "WrongPassword!",
                NewPassword = newPassword
            })
        };
        wrongRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", auth.AccessToken);
        Assert.Equal(HttpStatusCode.Unauthorized, (await _client.SendAsync(wrongRequest)).StatusCode);

        // Same password -> 400
        using var sameRequest = new HttpRequestMessage(HttpMethod.Put, "/api/users/me/password")
        {
            Content = JsonContent.Create(new ChangePasswordRequest
            {
                CurrentPassword = oldPassword,
                NewPassword = oldPassword
            })
        };
        sameRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", auth.AccessToken);
        Assert.Equal(HttpStatusCode.BadRequest, (await _client.SendAsync(sameRequest)).StatusCode);

        // Valid change -> 204
        using var validRequest = new HttpRequestMessage(HttpMethod.Put, "/api/users/me/password")
        {
            Content = JsonContent.Create(new ChangePasswordRequest
            {
                CurrentPassword = oldPassword,
                NewPassword = newPassword
            })
        };
        validRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", auth.AccessToken);
        Assert.Equal(HttpStatusCode.NoContent, (await _client.SendAsync(validRequest)).StatusCode);

        // Old refresh token revoked -> 401
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await _client.PostAsJsonAsync("/api/auth/refresh", new RefreshTokenRequest { RefreshToken = auth.RefreshToken })).StatusCode);

        // Old password fails login -> 401
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await _client.PostAsJsonAsync("/api/auth/login", new LoginRequest { Email = auth.User.Email, Password = oldPassword })).StatusCode);

        // New password succeeds -> 200
        Assert.Equal(HttpStatusCode.OK,
            (await _client.PostAsJsonAsync("/api/auth/login", new LoginRequest { Email = auth.User.Email, Password = newPassword })).StatusCode);
    }

    [Fact]
    public async Task GetSessions_AndLogoutAll_RevokesAllActiveRefreshTokens()
    {
        const string password = "StrongPassword123!";
        var firstAuth = await RegisterUserAsync(password: password);
        var loginResponse = await _client.PostAsJsonAsync("/api/auth/login", new LoginRequest
        {
            Email = firstAuth.User.Email,
            Password = password
        });
        Assert.Equal(HttpStatusCode.OK, loginResponse.StatusCode);
        var secondAuth = await loginResponse.Content.ReadFromJsonAsync<AuthResponse>();
        Assert.NotNull(secondAuth);

        // Check active sessions count == 2
        using var sessionsRequest = new HttpRequestMessage(HttpMethod.Get, "/api/auth/sessions");
        sessionsRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", secondAuth.AccessToken);
        var sessionsResponse = await _client.SendAsync(sessionsRequest);
        Assert.Equal(HttpStatusCode.OK, sessionsResponse.StatusCode);
        var sessions = await sessionsResponse.Content.ReadFromJsonAsync<List<SessionResponse>>();
        Assert.NotNull(sessions);
        Assert.Equal(2, sessions.Count);

        // Logout all -> revokes 2
        using var logoutAllRequest = new HttpRequestMessage(HttpMethod.Post, "/api/auth/logout-all");
        logoutAllRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", secondAuth.AccessToken);
        var logoutAllResponse = await _client.SendAsync(logoutAllRequest);
        Assert.Equal(HttpStatusCode.OK, logoutAllResponse.StatusCode);
        var logoutResult = await logoutAllResponse.Content.ReadFromJsonAsync<LogoutAllResponse>();
        Assert.NotNull(logoutResult);
        Assert.Equal(2, logoutResult.RevokedSessionsCount);

        // Sessions now empty
        using var emptySessionsRequest = new HttpRequestMessage(HttpMethod.Get, "/api/auth/sessions");
        emptySessionsRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", secondAuth.AccessToken);
        var emptySessions = await (await _client.SendAsync(emptySessionsRequest)).Content.ReadFromJsonAsync<List<SessionResponse>>();
        Assert.NotNull(emptySessions);
        Assert.Empty(emptySessions);

        // Both refresh tokens fail
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await _client.PostAsJsonAsync("/api/auth/refresh", new RefreshTokenRequest { RefreshToken = firstAuth.RefreshToken })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await _client.PostAsJsonAsync("/api/auth/refresh", new RefreshTokenRequest { RefreshToken = secondAuth.RefreshToken })).StatusCode);
    }

    [Fact]
    public async Task DeleteMe_WithValidPassword_DeletesAccountAndPreventsLogin()
    {
        const string password = "StrongPassword123!";
        var auth = await RegisterUserAsync(password: password);
        var observer = await RegisterUserAsync();

        // Wrong password -> 401
        using var wrongDeleteRequest = new HttpRequestMessage(HttpMethod.Delete, "/api/users/me")
        {
            Content = JsonContent.Create(new DeleteAccountRequest { Password = "WrongPassword!" })
        };
        wrongDeleteRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", auth.AccessToken);
        Assert.Equal(HttpStatusCode.Unauthorized, (await _client.SendAsync(wrongDeleteRequest)).StatusCode);

        // Valid password -> 204
        using var deleteRequest = new HttpRequestMessage(HttpMethod.Delete, "/api/users/me")
        {
            Content = JsonContent.Create(new DeleteAccountRequest { Password = password })
        };
        deleteRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", auth.AccessToken);
        Assert.Equal(HttpStatusCode.NoContent, (await _client.SendAsync(deleteRequest)).StatusCode);

        // Subsequent login -> 401
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await _client.PostAsJsonAsync("/api/auth/login", new LoginRequest { Email = auth.User.Email, Password = password })).StatusCode);

        // Lookup by ID -> 404
        using var lookupRequest = new HttpRequestMessage(HttpMethod.Get, $"/api/users/{auth.User.Id}");
        lookupRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", observer.AccessToken);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.SendAsync(lookupRequest)).StatusCode);
    }
}
