using System.ComponentModel.DataAnnotations;

namespace AuthApi.DTOs;

public sealed record LogoutRequest
{
    [Required]
    public string RefreshToken { get; init; } = string.Empty;
}
