using System.ComponentModel.DataAnnotations;

namespace AuthApi.DTOs;

public sealed record DeleteAccountRequest
{
    [Required]
    public string Password { get; init; } = string.Empty;
}
