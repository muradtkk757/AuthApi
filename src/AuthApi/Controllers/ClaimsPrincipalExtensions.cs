using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using AuthApi.Exceptions;

namespace AuthApi.Controllers;

internal static class ClaimsPrincipalExtensions
{
    public static Guid GetUserId(this ClaimsPrincipal principal)
    {
        var subject = principal.FindFirstValue(JwtRegisteredClaimNames.Sub);

        if (!Guid.TryParse(subject, out var userId))
        {
            throw new UnauthorizedException("Invalid or missing user identifier in token.");
        }

        return userId;
    }
}
