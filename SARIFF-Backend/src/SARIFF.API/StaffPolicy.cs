using System.Security.Claims;
using SARIFF.Infrastructure.Services;

namespace SARIFF.API;

/// <summary>L3: who counts as the bureau's manager for the ManagerOnly policy.</summary>
public static class StaffPolicy
{
    public static bool IsManager(ClaimsPrincipal user) =>
        user.IsInRole("OfficeUser") && user.FindFirst(AuthService.StaffRoleClaim)?.Value == AuthService.ManagerRole;
}
