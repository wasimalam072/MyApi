namespace MyApi.Application.Features.Permissions;

public sealed class UserPermissionService(
    IUserAuthorizationRepository repository,
    ILogger<UserPermissionService> logger) : IUserPermissionService
{
    private static readonly IReadOnlyDictionary<string, string> PermissionNames = ApplicationPermissions.All
        .ToDictionary(name => name, name => name, StringComparer.OrdinalIgnoreCase);

    private static readonly IReadOnlyList<PermissionDefinitionResponse> Catalog = Array.AsReadOnly(
        ApplicationPermissions.All.Select(name => new PermissionDefinitionResponse(name, name switch
        {
            ApplicationPermissions.UsersView => "View your own profile, or registered accounts as Admin or Manager.",
            ApplicationPermissions.UsersCreate => "Create user accounts as Admin or Manager.",
            ApplicationPermissions.UsersUpdate => "Update your own profile, or registered accounts as Admin or Manager.",
            ApplicationPermissions.UsersDelete => "Delete registered user accounts as Admin.",
            _ => name
        })).ToArray());

    public ApiResponse<IReadOnlyList<PermissionDefinitionResponse>> GetAvailablePermissions() =>
        ApiResponse<IReadOnlyList<PermissionDefinitionResponse>>.CreateSuccess(
            (int)HttpStatusCode.OK, "Available permissions retrieved.", Catalog, CreateTraceId());

    public async Task<ApiResponse<UserPermissionsResponse>> GetUserPermissionsAsync(
        string userId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string traceId = CreateTraceId();
        if (string.IsNullOrWhiteSpace(userId)) return InvalidUserId(traceId);

        User? user = await repository.FindUserAsync(userId.Trim(), cancellationToken);
        if (user is null) return UserNotFound(traceId);

        string[] assigned = await repository.GetAssignedPermissionsAsync(user.Id, cancellationToken);

        return ApiResponse<UserPermissionsResponse>.CreateSuccess(
            (int)HttpStatusCode.OK, "User permissions retrieved.",
            await MapResponseAsync(user, assigned, cancellationToken), traceId);
    }

    public async Task<ApiResponse<UserPermissionsResponse>> UpdateUserPermissionsAsync(
        string userId,
        UpdateUserPermissionsRequest request,
        string actingUserId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        string traceId = CreateTraceId();

        if (string.IsNullOrWhiteSpace(actingUserId))
        {
            return ApiResponse<UserPermissionsResponse>.CreateFailure(
                (int)HttpStatusCode.Unauthorized, "Please sign in again.",
                ErrorCodes.Authentication.UserIdMissing, traceId);
        }
        if (string.IsNullOrWhiteSpace(userId)) return InvalidUserId(traceId);
        if (string.IsNullOrWhiteSpace(request.Version) || request.Version.Length > 128)
        {
            return ApiResponse<UserPermissionsResponse>.CreateFailure(
                (int)HttpStatusCode.BadRequest, "Provide the version returned when retrieving user permissions.",
                ErrorCodes.UserPermissions.VersionRequired, traceId);
        }
        if (request.Permissions is null || request.Permissions.Length > 100)
        {
            return InvalidSelection("Provide a permissions array with at most 100 entries. Use [] to remove direct permissions.", traceId);
        }

        var desired = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string? permission in request.Permissions)
        {
            if (string.IsNullOrWhiteSpace(permission) || permission.Length > 128 ||
                !PermissionNames.TryGetValue(permission.Trim(), out string? canonicalName))
            {
                return InvalidSelection("Every permission must be a non-empty name from the available permissions list.", traceId);
            }
            desired.Add(canonicalName);
        }

        User? user = await repository.FindUserAsync(userId.Trim(), cancellationToken);
        if (user is null) return UserNotFound(traceId);
        if (!string.Equals(user.ConcurrencyStamp, request.Version, StringComparison.Ordinal))
        {
            return Conflict(traceId);
        }

        string[] roles = await GetRoleNamesAsync(user.Id, cancellationToken);
        if (desired.Except(RolePermissions.ForRoles(roles), StringComparer.OrdinalIgnoreCase).Any())
        {
            return InvalidSelection("Permissions cannot exceed the user's current roles. Users can only view and update their own data; only Admins can delete accounts.", traceId);
        }

        string[] currentPermissions = await repository.GetAssignedPermissionsAsync(user.Id, cancellationToken);
        string[] assigned = Normalize(desired);

        // Only direct permission grants change; the repository preserves other claims.
        if (!currentPermissions.OrderBy(value => value, StringComparer.Ordinal)
            .SequenceEqual(assigned.OrderBy(value => value, StringComparer.Ordinal), StringComparer.Ordinal))
        {
            if (!await repository.ReplacePermissionsAsync(user, assigned, cancellationToken))
            {
                logger.LogWarning("Permission update conflicted. UserId={UserId} ActorId={ActorId} TraceId={TraceId}",
                    user.Id, actingUserId, traceId);
                return Conflict(traceId);
            }

            logger.LogInformation(
                "User permissions updated. UserId={UserId} ActorId={ActorId} Permissions={Permissions} TraceId={TraceId}",
                user.Id, actingUserId, assigned, traceId);
        }

        return ApiResponse<UserPermissionsResponse>.CreateSuccess(
            (int)HttpStatusCode.OK,
            "User permissions saved. Changes apply to the next authenticated request.",
            await MapResponseAsync(user, assigned, cancellationToken), traceId);
    }

    private async Task<UserPermissionsResponse> MapResponseAsync(
        User user, IEnumerable<string> assigned, CancellationToken cancellationToken)
    {
        string[] roles = await GetRoleNamesAsync(user.Id, cancellationToken);

        string[] inherited = await repository.GetInheritedPermissionsAsync(user.Id, cancellationToken);

        string[] normalizedAssigned = Normalize(assigned);
        string[] normalizedInherited = RolePermissions.Constrain(inherited, roles);
        return new UserPermissionsResponse
        {
            UserId = user.Id,
            FullName = user.FullName,
            Email = user.Email ?? string.Empty,
            Roles = Normalize(roles),
            AssignedPermissions = normalizedAssigned,
            InheritedPermissions = normalizedInherited,
            EffectivePermissions = RolePermissions.Constrain(normalizedAssigned.Concat(normalizedInherited), roles),
            Version = user.ConcurrencyStamp ?? string.Empty
        };
    }

    private Task<string[]> GetRoleNamesAsync(string userId, CancellationToken cancellationToken) =>
        repository.GetRoleNamesAsync(userId, cancellationToken);

    private static string[] Normalize(IEnumerable<string> values) => values
        .Where(value => !string.IsNullOrWhiteSpace(value))
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .OrderBy(value => value, StringComparer.OrdinalIgnoreCase)
        .ToArray();

    private static ApiResponse<UserPermissionsResponse> InvalidSelection(string message, string traceId) =>
        ApiResponse<UserPermissionsResponse>.CreateFailure(
            (int)HttpStatusCode.BadRequest, message, ErrorCodes.UserPermissions.InvalidSelection, traceId);

    private static ApiResponse<UserPermissionsResponse> InvalidUserId(string traceId) =>
        ApiResponse<UserPermissionsResponse>.CreateFailure(
            (int)HttpStatusCode.BadRequest, "A valid user ID is required.", ErrorCodes.Users.IdRequired, traceId);

    private static ApiResponse<UserPermissionsResponse> UserNotFound(string traceId) =>
        ApiResponse<UserPermissionsResponse>.CreateFailure(
            (int)HttpStatusCode.NotFound, "The requested user could not be found.", ErrorCodes.Users.NotFound, traceId);

    private static ApiResponse<UserPermissionsResponse> Conflict(string traceId) =>
        ApiResponse<UserPermissionsResponse>.CreateFailure(
            (int)HttpStatusCode.Conflict,
            "This user was changed by another request. Retrieve their current permissions and retry with the new version.",
            ErrorCodes.UserPermissions.Conflict, traceId);

    private static string CreateTraceId() => Activity.Current?.Id ?? Guid.NewGuid().ToString();
}
