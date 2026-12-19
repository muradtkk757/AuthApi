namespace AuthApi.DTOs;

public sealed record UserProfileResponse(
    Guid Id,
    string FullName,
    string Email,
    DateTime CreatedAtUtc,
    DateTime UpdatedAtUtc,
    DateTime? LastLoginAtUtc);
