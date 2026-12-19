namespace AuthApi.DTOs;

public sealed record PagedUsersResponse(
    IReadOnlyList<UserProfileResponse> Items,
    int Page,
    int PageSize,
    int TotalCount,
    int TotalPages);
