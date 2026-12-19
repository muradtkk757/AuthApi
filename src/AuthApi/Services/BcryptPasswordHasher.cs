using AuthApi.Options;
using Microsoft.Extensions.Options;

namespace AuthApi.Services;

public sealed class BcryptPasswordHasher(IOptions<SecurityOptions> securityOptions) : IPasswordHasher
{
    private readonly int _workFactor = securityOptions.Value.BcryptWorkFactor;

    public string Hash(string password) =>
        BCrypt.Net.BCrypt.HashPassword(password, _workFactor);

    public bool Verify(string password, string passwordHash) =>
        BCrypt.Net.BCrypt.Verify(password, passwordHash);
}
