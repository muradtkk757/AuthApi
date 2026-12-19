using System.ComponentModel.DataAnnotations;

namespace AuthApi.DTOs;

public sealed record RefreshTokenRequest
{
    [Required]
    public string RefreshToken { get; init; } = string.Empty;
}
