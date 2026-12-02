using System.Security.Claims;

namespace Jellyfin.Plugin.FancyLyrics.Controllers;

/// <summary>Reads the Jellyfin user from the claims set by Jellyfin's authentication handler.</summary>
internal static class UserClaims
{
    private const string UserIdClaim = "Jellyfin-UserId";

    public static Guid? GetUserId(this ClaimsPrincipal user)
        => Guid.TryParse(user.FindFirst(UserIdClaim)?.Value, out var id) ? id : null;
}
