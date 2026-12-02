namespace MyApi.Application.Abstractions.Persistence;

public sealed record RolePermission(string RoleName, string? Permission);

/// <summary>Authorization reads and atomic, version-checked writes.</summary>
public interface IUserAuthorizationRepository
{
    Task<User?> FindUserAsync(string userId, CancellationToken cancellationToken);
    Task<string[]> GetRoleNamesAsync(string userId, CancellationToken cancellationToken);
    Task<string[]> GetRoleIdsAsync(string userId, CancellationToken cancellationToken);
    Task<IReadOnlyList<Role>> GetRolesAsync(CancellationToken cancellationToken);
    Task<IReadOnlyList<RolePermission>> GetRolePermissionsAsync(CancellationToken cancellationToken);
    Task<string[]> GetAssignedPermissionsAsync(string userId, CancellationToken cancellationToken);
    Task<string[]> GetInheritedPermissionsAsync(string userId, CancellationToken cancellationToken);

    /// <summary>Returns false on a version conflict; updates the supplied user's version on success.</summary>
    Task<bool> ReplacePermissionsAsync(User user, IReadOnlyCollection<string> permissions, CancellationToken cancellationToken);

    /// <summary>Returns false on a version conflict; updates the supplied user's version on success.</summary>
    Task<bool> ReplaceRolesAsync(User user, IReadOnlyCollection<string> roleIds, CancellationToken cancellationToken);
}
