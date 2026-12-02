namespace MyApi.Application.Features.Permissions;

/// <summary>
/// Combines direct and inherited permissions within the user's current role limits.
/// </summary>
public sealed class PermissionService : IPermissionService
{
    private readonly IUserIdentityService _identityService;
    private readonly ILogger<PermissionService> _logger;

    public PermissionService(
        IUserIdentityService identityService,
        ILogger<PermissionService> logger)
    {
        _identityService = identityService;
        _logger = logger;
    }

    public async Task<IReadOnlyList<string>> GetEffectivePermissionsAsync(
        User user,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(user);
        cancellationToken.ThrowIfCancellationRequested();

        IList<string> roles = await _identityService.GetRolesAsync(user);
        return await GetEffectivePermissionsAsync(user, roles, cancellationToken);
    }

    public async Task<IReadOnlyList<string>> GetEffectivePermissionsAsync(
        User user,
        IEnumerable<string> roles,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(user);
        ArgumentNullException.ThrowIfNull(roles);
        cancellationToken.ThrowIfCancellationRequested();

        var permissions = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        AddPermissions(permissions, await _identityService.GetClaimsAsync(user));
        string[] currentRoles = roles.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

        // Query the identity provider sequentially to support scoped backing stores.
        foreach (string roleName in currentRoles)
        {
            cancellationToken.ThrowIfCancellationRequested();
            IList<Claim>? roleClaims = await _identityService.GetRoleClaimsAsync(roleName);
            if (roleClaims is null)
            {
                _logger.LogWarning(
                    "Role {RoleName} assigned to UserId={UserId} could not be found.", roleName, user.Id);
                continue;
            }

            cancellationToken.ThrowIfCancellationRequested();
            AddPermissions(permissions, roleClaims);
        }

        cancellationToken.ThrowIfCancellationRequested();
        return RolePermissions.Constrain(permissions, currentRoles);
    }

    private static void AddPermissions(ISet<string> permissions, IEnumerable<Claim> claims)
    {
        foreach (Claim claim in claims)
        {
            if (claim.Type == CustomClaimTypes.Permission && !string.IsNullOrWhiteSpace(claim.Value))
            {
                permissions.Add(claim.Value);
            }
        }
    }
}
