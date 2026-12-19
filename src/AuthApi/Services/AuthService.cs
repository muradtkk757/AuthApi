using AuthApi.Data;
using AuthApi.DTOs;
using AuthApi.Exceptions;
using AuthApi.Models;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace AuthApi.Services;

public sealed class AuthService(
    AppDbContext dbContext,
    IPasswordHasher passwordHasher,
    ITokenService tokenService,
    ILogger<AuthService> logger) : IAuthService
{
    public async Task<AuthResponse> RegisterAsync(
        RegisterRequest request,
        CancellationToken cancellationToken = default)
    {
        var normalizedEmail = NormalizeEmail(request.Email);
        var trimmedName = request.FullName.Trim();

        var emailExists = await dbContext.Users
            .AsNoTracking()
            .AnyAsync(u => u.Email == normalizedEmail, cancellationToken);

        if (emailExists)
        {
            throw new ConflictException("An account with this email already exists.");
        }

        var now = DateTime.UtcNow;
        var user = new User
        {
            Id = Guid.NewGuid(),
            FullName = trimmedName,
            Email = normalizedEmail,
            PasswordHash = passwordHasher.Hash(request.Password),
            CreatedAtUtc = now,
            UpdatedAtUtc = now,
            LastLoginAtUtc = now
        };

        var (accessToken, accessExpiresAtUtc) = tokenService.GenerateAccessToken(user);
        var (rawRefreshToken, refreshTokenHash, refreshExpiresAtUtc) = tokenService.GenerateRefreshToken();

        var refreshToken = new RefreshToken
        {
            Id = Guid.NewGuid(),
            UserId = user.Id,
            TokenHash = refreshTokenHash,
            ExpiresAtUtc = refreshExpiresAtUtc,
            CreatedAtUtc = now
        };

        dbContext.Users.Add(user);
        dbContext.RefreshTokens.Add(refreshToken);

        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (IsUniqueConstraintViolation(ex))
        {
            throw new ConflictException("An account with this email already exists.");
        }

        logger.LogInformation("Registered new user {UserId}", user.Id);

        return BuildAuthResponse(user, accessToken, accessExpiresAtUtc, rawRefreshToken, refreshExpiresAtUtc);
    }

    public async Task<AuthResponse> LoginAsync(
        LoginRequest request,
        CancellationToken cancellationToken = default)
    {
        var normalizedEmail = NormalizeEmail(request.Email);

        var user = await dbContext.Users
            .SingleOrDefaultAsync(u => u.Email == normalizedEmail, cancellationToken);

        if (user is null || !passwordHasher.Verify(request.Password, user.PasswordHash))
        {
            throw new UnauthorizedException("Invalid email or password.");
        }

        var now = DateTime.UtcNow;
        user.LastLoginAtUtc = now;

        var (accessToken, accessExpiresAtUtc) = tokenService.GenerateAccessToken(user);
        var (rawRefreshToken, refreshTokenHash, refreshExpiresAtUtc) = tokenService.GenerateRefreshToken();

        dbContext.RefreshTokens.Add(new RefreshToken
        {
            Id = Guid.NewGuid(),
            UserId = user.Id,
            TokenHash = refreshTokenHash,
            ExpiresAtUtc = refreshExpiresAtUtc,
            CreatedAtUtc = now
        });

        await dbContext.SaveChangesAsync(cancellationToken);

        logger.LogInformation("User {UserId} logged in", user.Id);

        return BuildAuthResponse(user, accessToken, accessExpiresAtUtc, rawRefreshToken, refreshExpiresAtUtc);
    }

    public async Task<AuthResponse> RefreshAsync(
        RefreshTokenRequest request,
        CancellationToken cancellationToken = default)
    {
        var incomingHash = tokenService.HashRefreshToken(request.RefreshToken);

        var existingToken = await dbContext.RefreshTokens
            .Include(t => t.User)
            .SingleOrDefaultAsync(t => t.TokenHash == incomingHash, cancellationToken);

        if (existingToken is null)
        {
            throw new UnauthorizedException("Invalid refresh token.");
        }

        var now = DateTime.UtcNow;

        if (existingToken.IsRevoked)
        {
            // Reuse detection: revoke all remaining active refresh tokens for this user.
            var activeTokens = await dbContext.RefreshTokens
                .Where(t => t.UserId == existingToken.UserId && t.RevokedAtUtc == null && t.ExpiresAtUtc > now)
                .ToListAsync(cancellationToken);

            foreach (var activeToken in activeTokens)
            {
                activeToken.RevokedAtUtc = now;
            }

            if (activeTokens.Count > 0)
            {
                await dbContext.SaveChangesAsync(cancellationToken);
            }

            logger.LogWarning(
                "Refresh token reuse detected for user {UserId}; revoked {RevokedCount} active tokens",
                existingToken.UserId,
                activeTokens.Count);

            throw new UnauthorizedException("Refresh token has been revoked.");
        }

        if (existingToken.IsExpired)
        {
            throw new UnauthorizedException("Refresh token has expired.");
        }

        var (accessToken, accessExpiresAtUtc) = tokenService.GenerateAccessToken(existingToken.User);
        var (newRawRefreshToken, newRefreshTokenHash, newRefreshExpiresAtUtc) = tokenService.GenerateRefreshToken();

        existingToken.RevokedAtUtc = now;
        existingToken.ReplacedByTokenHash = newRefreshTokenHash;

        dbContext.RefreshTokens.Add(new RefreshToken
        {
            Id = Guid.NewGuid(),
            UserId = existingToken.UserId,
            TokenHash = newRefreshTokenHash,
            ExpiresAtUtc = newRefreshExpiresAtUtc,
            CreatedAtUtc = now
        });

        await dbContext.SaveChangesAsync(cancellationToken);

        return BuildAuthResponse(
            existingToken.User,
            accessToken,
            accessExpiresAtUtc,
            newRawRefreshToken,
            newRefreshExpiresAtUtc);
    }

    public async Task LogoutAsync(
        Guid userId,
        LogoutRequest request,
        CancellationToken cancellationToken = default)
    {
        var tokenHash = tokenService.HashRefreshToken(request.RefreshToken);

        var existingToken = await dbContext.RefreshTokens
            .SingleOrDefaultAsync(t => t.TokenHash == tokenHash && t.UserId == userId, cancellationToken);

        if (existingToken is not null && !existingToken.IsRevoked)
        {
            existingToken.RevokedAtUtc = DateTime.UtcNow;
            await dbContext.SaveChangesAsync(cancellationToken);
            logger.LogInformation("User {UserId} logged out and revoked refresh token", userId);
        }
    }

    public async Task<LogoutAllResponse> LogoutAllAsync(
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        var now = DateTime.UtcNow;

        var activeTokens = await dbContext.RefreshTokens
            .Where(t => t.UserId == userId && t.RevokedAtUtc == null && t.ExpiresAtUtc > now)
            .ToListAsync(cancellationToken);

        foreach (var token in activeTokens)
        {
            token.RevokedAtUtc = now;
        }

        if (activeTokens.Count > 0)
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }

        logger.LogInformation("User {UserId} logged out from all sessions ({Count} revoked)", userId, activeTokens.Count);

        return new LogoutAllResponse(activeTokens.Count);
    }

    public async Task<IReadOnlyList<SessionResponse>> GetActiveSessionsAsync(
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        var now = DateTime.UtcNow;

        return await dbContext.RefreshTokens
            .AsNoTracking()
            .Where(t => t.UserId == userId && t.RevokedAtUtc == null && t.ExpiresAtUtc > now)
            .OrderByDescending(t => t.CreatedAtUtc)
            .Select(t => new SessionResponse(t.Id, t.CreatedAtUtc, t.ExpiresAtUtc, true))
            .ToListAsync(cancellationToken);
    }

    private static string NormalizeEmail(string email) =>
        email.Trim().ToLowerInvariant();

    private static bool IsUniqueConstraintViolation(DbUpdateException exception) =>
        exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation };

    private static AuthResponse BuildAuthResponse(
        User user,
        string accessToken,
        DateTime accessExpiresAtUtc,
        string refreshToken,
        DateTime refreshExpiresAtUtc) =>
        new(
            accessToken,
            "Bearer",
            accessExpiresAtUtc,
            refreshToken,
            refreshExpiresAtUtc,
            UserService.ToProfileResponse(user));
}
