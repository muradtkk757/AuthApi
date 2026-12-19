namespace AuthApi.DTOs;

public sealed record SessionResponse(
    Guid Id,
    DateTime CreatedAtUtc,
    DateTime ExpiresAtUtc,
    bool IsActive);
