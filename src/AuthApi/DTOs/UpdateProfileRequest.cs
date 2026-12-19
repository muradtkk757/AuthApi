using System.ComponentModel.DataAnnotations;

namespace AuthApi.DTOs;

public sealed record UpdateProfileRequest
{
    [Required]
    [StringLength(100, MinimumLength = 2)]
    public string FullName { get; init; } = string.Empty;
}
