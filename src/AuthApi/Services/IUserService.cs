using AuthApi.DTOs;

namespace AuthApi.Services;

public interface IUserService
{
    Task<PagedUsersResponse> GetUsersAsync(string? search, int page, int pageSize, CancellationToken cancellationToken = default);
    Task<UserProfileResponse> GetByIdAsync(Guid id, CancellationToken cancellationToken = default);
    Task<UserProfileResponse> GetProfileAsync(Guid userId, CancellationToken cancellationToken = default);
    Task<UserProfileResponse> UpdateProfileAsync(Guid userId, UpdateProfileRequest request, CancellationToken cancellationToken = default);
    Task ChangePasswordAsync(Guid userId, ChangePasswordRequest request, CancellationToken cancellationToken = default);
    Task DeleteAccountAsync(Guid userId, DeleteAccountRequest request, CancellationToken cancellationToken = default);
}
