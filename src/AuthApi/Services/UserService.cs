using AuthApi.Data;
using AuthApi.DTOs;
using AuthApi.Exceptions;
using AuthApi.Models;
using Microsoft.EntityFrameworkCore;

namespace AuthApi.Services;

public sealed class UserService(
    AppDbContext dbContext,
    IPasswordHasher passwordHasher) : IUserService
{
    public async Task<PagedUsersResponse> GetUsersAsync(
        string? search,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default)
    {
        if (page < 1)
        {
            throw new BadRequestException("Page must be greater than or equal to 1.");
        }

        if (pageSize is < 1 or > 50)
        {
            throw new BadRequestException("PageSize must be between 1 and 50.");
        }

        var query = dbContext.Users.AsNoTracking();

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim().ToLowerInvariant();
            query = query.Where(u =>
                u.FullName.ToLower().Contains(term) ||
                u.Email.ToLower().Contains(term));
        }

        var totalCount = await query.CountAsync(cancellationToken);
        var totalPages = totalCount == 0 ? 0 : (int)Math.Ceiling(totalCount / (double)pageSize);

        var users = await query
            .OrderByDescending(u => u.CreatedAtUtc)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);

        return new PagedUsersResponse(
            users.Select(ToProfileResponse).ToList(),
            page,
            pageSize,
            totalCount,
            totalPages);
    }

    public async Task<UserProfileResponse> GetByIdAsync(
        Guid id,
        CancellationToken cancellationToken = default)
    {
        var user = await dbContext.Users
            .AsNoTracking()
            .SingleOrDefaultAsync(u => u.Id == id, cancellationToken)
            ?? throw new NotFoundException("User not found.");

        return ToProfileResponse(user);
    }

    public async Task<UserProfileResponse> GetProfileAsync(
        Guid userId,
        CancellationToken cancellationToken = default) =>
        await GetByIdAsync(userId, cancellationToken);

    public async Task<UserProfileResponse> UpdateProfileAsync(
        Guid userId,
        UpdateProfileRequest request,
        CancellationToken cancellationToken = default)
    {
        var user = await dbContext.Users
            .SingleOrDefaultAsync(u => u.Id == userId, cancellationToken)
            ?? throw new NotFoundException("User not found.");

        user.FullName = request.FullName.Trim();
        user.UpdatedAtUtc = DateTime.UtcNow;

        await dbContext.SaveChangesAsync(cancellationToken);

        return ToProfileResponse(user);
    }

    public async Task ChangePasswordAsync(
        Guid userId,
        ChangePasswordRequest request,
        CancellationToken cancellationToken = default)
    {
        var user = await dbContext.Users
            .SingleOrDefaultAsync(u => u.Id == userId, cancellationToken)
            ?? throw new NotFoundException("User not found.");

        if (!passwordHasher.Verify(request.CurrentPassword, user.PasswordHash))
        {
            throw new UnauthorizedException("Current password is incorrect.");
        }

        if (request.CurrentPassword == request.NewPassword)
        {
            throw new BadRequestException("New password must be different from the current password.");
        }

        var now = DateTime.UtcNow;
        user.PasswordHash = passwordHasher.Hash(request.NewPassword);
        user.UpdatedAtUtc = now;

        // Revoke all active refresh tokens after a password change.
        var activeTokens = await dbContext.RefreshTokens
            .Where(t => t.UserId == userId && t.RevokedAtUtc == null && t.ExpiresAtUtc > now)
            .ToListAsync(cancellationToken);

        foreach (var token in activeTokens)
        {
            token.RevokedAtUtc = now;
        }

        await dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task DeleteAccountAsync(
        Guid userId,
        DeleteAccountRequest request,
        CancellationToken cancellationToken = default)
    {
        var query = dbContext.Users.AsQueryable();

        // EF Core InMemory does not enforce database-level ON DELETE CASCADE for untracked dependents.
        if (!dbContext.Database.IsRelational())
        {
            query = query.Include(u => u.RefreshTokens);
        }

        var user = await query
            .SingleOrDefaultAsync(u => u.Id == userId, cancellationToken)
            ?? throw new NotFoundException("User not found.");

        if (!passwordHasher.Verify(request.Password, user.PasswordHash))
        {
            throw new UnauthorizedException("Password is incorrect.");
        }

        dbContext.Users.Remove(user);
        await dbContext.SaveChangesAsync(cancellationToken);
    }

    internal static UserProfileResponse ToProfileResponse(User user) =>
        new(
            user.Id,
            user.FullName,
            user.Email,
            user.CreatedAtUtc,
            user.UpdatedAtUtc,
            user.LastLoginAtUtc);
}
