using System.ComponentModel.DataAnnotations;

namespace AuthApi.Options;

public sealed class SecurityOptions
{
    public const string SectionName = "Security";

    [Range(4, 14)]
    public int BcryptWorkFactor { get; set; } = 11;
}
