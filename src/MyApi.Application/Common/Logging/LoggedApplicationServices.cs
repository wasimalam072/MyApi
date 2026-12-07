namespace MyApi.Application.Common.Logging;

// Explicit decorators keep lifecycle logging around the full awaited method,
// including early returns, exceptions, and finally blocks in the implementation.
internal sealed class LoggedAuthService(AuthService inner, ILogger<AuthService> logger) : IAuthService
{
    public Task<ApiResponse<RegisterResponse>> RegisterAsync(RegisterRequest request, CancellationToken cancellationToken = default) =>
        OperationLog.RunApiAsync(logger, "AuthService.RegisterAsync", () => inner.RegisterAsync(request, cancellationToken), cancellationToken);
    public Task<ApiResponse<LoginResponse>> LoginAsync(LoginRequest request, CancellationToken cancellationToken = default) =>
        OperationLog.RunApiAsync(logger, "AuthService.LoginAsync", () => inner.LoginAsync(request, cancellationToken), cancellationToken);
    public Task<ApiResponse<LoginResponse>> RefreshAsync(RefreshTokenRequest request, CancellationToken cancellationToken = default) =>
        OperationLog.RunApiAsync(logger, "AuthService.RefreshAsync", () => inner.RefreshAsync(request, cancellationToken), cancellationToken);
    public Task<ApiResponse<object>> RevokeAsync(RefreshTokenRequest request, CancellationToken cancellationToken = default) =>
        OperationLog.RunApiAsync(logger, "AuthService.RevokeAsync", () => inner.RevokeAsync(request, cancellationToken), cancellationToken);
}

internal sealed class LoggedUserService(UserService inner, ILogger<UserService> logger) : IUserService
{
    public Task<ApiResponse<RegisteredUserResponse>> GetCurrentUserAsync(string currentUserId, CancellationToken cancellationToken = default) =>
        OperationLog.RunApiAsync(logger, "UserService.GetCurrentUserAsync", () => inner.GetCurrentUserAsync(currentUserId, cancellationToken), cancellationToken);
    public Task<ApiResponse<RegisteredUserResponse>> UpdateUserAsync(string currentUserId, UpdateUserRequest request, CancellationToken cancellationToken = default) =>
        OperationLog.RunApiAsync(logger, "UserService.UpdateUserAsync", () => inner.UpdateUserAsync(currentUserId, request, cancellationToken), cancellationToken);
}

internal sealed class LoggedAdminUsersService(AdminUsersService inner, ILogger<AdminUsersService> logger) : IAdminUsersService
{
    public Task<ApiResponse<RegisterResponse>> CreateUserAsync(RegisterRequest request, CancellationToken cancellationToken = default) =>
        OperationLog.RunApiAsync(logger, "AdminUsersService.CreateUserAsync", () => inner.CreateUserAsync(request, cancellationToken), cancellationToken);
    public Task<ApiResponse<RegisteredUserResponse>> UpdateUserAsync(string userId, UpdateUserRequest request, CancellationToken cancellationToken = default) =>
        OperationLog.RunApiAsync(logger, "AdminUsersService.UpdateUserAsync", () => inner.UpdateUserAsync(userId, request, cancellationToken), cancellationToken);
    public Task<ApiResponse<IReadOnlyList<RegisteredUserResponse>>> GetAllRegisteredUsersAsync(CancellationToken cancellationToken = default) =>
        OperationLog.RunApiAsync(logger, "AdminUsersService.GetAllRegisteredUsersAsync", () => inner.GetAllRegisteredUsersAsync(cancellationToken), cancellationToken);
    public Task<ApiResponse<DeleteUserResponse>> DeleteUserAsync(string userId, CancellationToken cancellationToken = default) =>
        OperationLog.RunApiAsync(logger, "AdminUsersService.DeleteUserAsync", () => inner.DeleteUserAsync(userId, cancellationToken), cancellationToken);
}

internal sealed class LoggedPermissionService(PermissionService inner, ILogger<PermissionService> logger) : IPermissionService
{
    public Task<IReadOnlyList<string>> GetEffectivePermissionsAsync(User user, CancellationToken cancellationToken = default) =>
        OperationLog.RunAsync(logger, "PermissionService.GetEffectivePermissionsAsync", () => inner.GetEffectivePermissionsAsync(user, cancellationToken), cancellationToken, LogLevel.Debug);
    public Task<IReadOnlyList<string>> GetEffectivePermissionsAsync(User user, IEnumerable<string> roles, CancellationToken cancellationToken = default) =>
        OperationLog.RunAsync(logger, "PermissionService.GetEffectivePermissionsAsync", () => inner.GetEffectivePermissionsAsync(user, roles, cancellationToken), cancellationToken, LogLevel.Debug);
}

internal sealed class LoggedUserResponseMapper(UserResponseMapper inner, ILogger<UserResponseMapper> logger) : IUserResponseMapper
{
    public Task<RegisteredUserResponse> MapAsync(User user, CancellationToken cancellationToken = default) =>
        OperationLog.RunAsync(logger, "UserResponseMapper.MapAsync", () => inner.MapAsync(user, cancellationToken), cancellationToken, LogLevel.Debug);
}

internal sealed class LoggedUserPermissionService(UserPermissionService inner, ILogger<UserPermissionService> logger) : IUserPermissionService
{
    public ApiResponse<IReadOnlyList<PermissionDefinitionResponse>> GetAvailablePermissions() =>
        OperationLog.Run(logger, "UserPermissionService.GetAvailablePermissions", inner.GetAvailablePermissions,
            LogLevel.Information, result => result.StatusCode);
    public Task<ApiResponse<UserPermissionsResponse>> GetUserPermissionsAsync(string userId, CancellationToken cancellationToken = default) =>
        OperationLog.RunApiAsync(logger, "UserPermissionService.GetUserPermissionsAsync", () => inner.GetUserPermissionsAsync(userId, cancellationToken), cancellationToken);
    public Task<ApiResponse<UserPermissionsResponse>> UpdateUserPermissionsAsync(string userId, UpdateUserPermissionsRequest request, string actingUserId, CancellationToken cancellationToken = default) =>
        OperationLog.RunApiAsync(logger, "UserPermissionService.UpdateUserPermissionsAsync", () => inner.UpdateUserPermissionsAsync(userId, request, actingUserId, cancellationToken), cancellationToken);
}

internal sealed class LoggedUserRoleService(UserRoleService inner, ILogger<UserRoleService> logger) : IUserRoleService
{
    public Task<ApiResponse<IReadOnlyList<RoleDefinitionResponse>>> GetAvailableRolesAsync(CancellationToken cancellationToken = default) =>
        OperationLog.RunApiAsync(logger, "UserRoleService.GetAvailableRolesAsync", () => inner.GetAvailableRolesAsync(cancellationToken), cancellationToken);
    public Task<ApiResponse<UserRolesResponse>> GetUserRolesAsync(string userId, CancellationToken cancellationToken = default) =>
        OperationLog.RunApiAsync(logger, "UserRoleService.GetUserRolesAsync", () => inner.GetUserRolesAsync(userId, cancellationToken), cancellationToken);
    public Task<ApiResponse<UserRolesResponse>> UpdateUserRolesAsync(string userId, UpdateUserRolesRequest request, string actingUserId, CancellationToken cancellationToken = default) =>
        OperationLog.RunApiAsync(logger, "UserRoleService.UpdateUserRolesAsync", () => inner.UpdateUserRolesAsync(userId, request, actingUserId, cancellationToken), cancellationToken);
}
