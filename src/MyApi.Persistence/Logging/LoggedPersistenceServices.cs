using System.Security.Claims;
using Microsoft.Extensions.Logging;
using MyApi.Application.Common.Logging;
using MyApi.Persistence.Repositories;

namespace MyApi.Persistence.Logging;

internal sealed class LoggedUserIdentityService(UserIdentityService inner, ILogger<UserIdentityService> logger) : IUserIdentityService
{
    public Task<User?> FindByIdAsync(string userId) => OperationLog.RunAsync(logger,
        "UserIdentityService.FindByIdAsync", () => inner.FindByIdAsync(userId), level: LogLevel.Debug);

    public Task<User?> FindByEmailAsync(string email) => OperationLog.RunAsync(logger,
        "UserIdentityService.FindByEmailAsync", () => inner.FindByEmailAsync(email), level: LogLevel.Debug);

    public Task<List<User>> GetUsersAsync(CancellationToken cancellationToken = default) => OperationLog.RunAsync(logger,
        "UserIdentityService.GetUsersAsync", () => inner.GetUsersAsync(cancellationToken), cancellationToken, LogLevel.Debug);

    public Task<IdentityOperationResult> CreateAsync(User user, string password) => OperationLog.RunAsync(logger,
        "UserIdentityService.CreateAsync", () => inner.CreateAsync(user, password), level: LogLevel.Debug);

    public Task<IdentityOperationResult> UpdateAsync(User user) => OperationLog.RunAsync(logger,
        "UserIdentityService.UpdateAsync", () => inner.UpdateAsync(user), level: LogLevel.Debug);

    public Task<IdentityOperationResult> DeleteAsync(User user) => OperationLog.RunAsync(logger,
        "UserIdentityService.DeleteAsync", () => inner.DeleteAsync(user), level: LogLevel.Debug);

    public Task<IdentityOperationResult> AddToRoleAsync(User user, string role) => OperationLog.RunAsync(logger,
        "UserIdentityService.AddToRoleAsync", () => inner.AddToRoleAsync(user, role), level: LogLevel.Debug);

    public Task<bool> RoleExistsAsync(string role) => OperationLog.RunAsync(logger,
        "UserIdentityService.RoleExistsAsync", () => inner.RoleExistsAsync(role), level: LogLevel.Debug);

    public Task<bool> IsLockedOutAsync(User user) => OperationLog.RunAsync(logger,
        "UserIdentityService.IsLockedOutAsync", () => inner.IsLockedOutAsync(user), level: LogLevel.Debug);

    public Task<PasswordSignInResult> CheckPasswordSignInAsync(User user, string password, bool lockoutOnFailure) =>
        OperationLog.RunAsync(logger, "UserIdentityService.CheckPasswordSignInAsync",
            () => inner.CheckPasswordSignInAsync(user, password, lockoutOnFailure), level: LogLevel.Debug);

    public Task<IList<string>> GetRolesAsync(User user) => OperationLog.RunAsync(logger,
        "UserIdentityService.GetRolesAsync", () => inner.GetRolesAsync(user), level: LogLevel.Debug);

    public Task<IList<Claim>> GetClaimsAsync(User user) => OperationLog.RunAsync(logger,
        "UserIdentityService.GetClaimsAsync", () => inner.GetClaimsAsync(user), level: LogLevel.Debug);

    public Task<IList<Claim>?> GetRoleClaimsAsync(string roleName) => OperationLog.RunAsync(logger,
        "UserIdentityService.GetRoleClaimsAsync", () => inner.GetRoleClaimsAsync(roleName), level: LogLevel.Debug);
}

internal sealed class LoggedUserAuthorizationRepository(UserAuthorizationRepository inner,
    ILogger<UserAuthorizationRepository> logger) : IUserAuthorizationRepository
{
    public Task<User?> FindUserAsync(string userId, CancellationToken cancellationToken) => OperationLog.RunAsync(logger,
        "UserAuthorizationRepository.FindUserAsync", () => inner.FindUserAsync(userId, cancellationToken), cancellationToken, LogLevel.Debug);

    public Task<string[]> GetRoleNamesAsync(string userId, CancellationToken cancellationToken) => OperationLog.RunAsync(logger,
        "UserAuthorizationRepository.GetRoleNamesAsync", () => inner.GetRoleNamesAsync(userId, cancellationToken), cancellationToken, LogLevel.Debug);

    public Task<string[]> GetRoleIdsAsync(string userId, CancellationToken cancellationToken) => OperationLog.RunAsync(logger,
        "UserAuthorizationRepository.GetRoleIdsAsync", () => inner.GetRoleIdsAsync(userId, cancellationToken), cancellationToken, LogLevel.Debug);

    public Task<IReadOnlyList<Role>> GetRolesAsync(CancellationToken cancellationToken) => OperationLog.RunAsync(logger,
        "UserAuthorizationRepository.GetRolesAsync", () => inner.GetRolesAsync(cancellationToken), cancellationToken, LogLevel.Debug);

    public Task<IReadOnlyList<RolePermission>> GetRolePermissionsAsync(CancellationToken cancellationToken) => OperationLog.RunAsync(logger,
        "UserAuthorizationRepository.GetRolePermissionsAsync", () => inner.GetRolePermissionsAsync(cancellationToken), cancellationToken, LogLevel.Debug);

    public Task<string[]> GetAssignedPermissionsAsync(string userId, CancellationToken cancellationToken) => OperationLog.RunAsync(logger,
        "UserAuthorizationRepository.GetAssignedPermissionsAsync", () => inner.GetAssignedPermissionsAsync(userId, cancellationToken), cancellationToken, LogLevel.Debug);

    public Task<string[]> GetInheritedPermissionsAsync(string userId, CancellationToken cancellationToken) => OperationLog.RunAsync(logger,
        "UserAuthorizationRepository.GetInheritedPermissionsAsync", () => inner.GetInheritedPermissionsAsync(userId, cancellationToken), cancellationToken, LogLevel.Debug);

    public Task<bool> ReplacePermissionsAsync(User user, IReadOnlyCollection<string> permissions, CancellationToken cancellationToken) =>
        OperationLog.RunAsync(logger, "UserAuthorizationRepository.ReplacePermissionsAsync",
            () => inner.ReplacePermissionsAsync(user, permissions, cancellationToken), cancellationToken, LogLevel.Debug,
            statusCode: success => success ? 200 : 409);

    public Task<bool> ReplaceRolesAsync(User user, IReadOnlyCollection<string> roleIds, CancellationToken cancellationToken) =>
        OperationLog.RunAsync(logger, "UserAuthorizationRepository.ReplaceRolesAsync",
            () => inner.ReplaceRolesAsync(user, roleIds, cancellationToken), cancellationToken, LogLevel.Debug,
            statusCode: success => success ? 200 : 409);
}

internal sealed class LoggedRefreshTokenRepository(RefreshTokenRepository inner,
    ILogger<RefreshTokenRepository> logger) : IRefreshTokenRepository
{
    public Task<RefreshToken?> FindByHashAsync(string hash, CancellationToken cancellationToken) => OperationLog.RunAsync(logger,
        "RefreshTokenRepository.FindByHashAsync", () => inner.FindByHashAsync(hash, cancellationToken), cancellationToken, LogLevel.Debug);

    public Task<bool> AddAsync(RefreshToken token, DateTime now, CancellationToken cancellationToken) => OperationLog.RunAsync(logger,
        "RefreshTokenRepository.AddAsync", () => inner.AddAsync(token, now, cancellationToken), cancellationToken, LogLevel.Debug,
        statusCode: success => success ? 200 : 409);

    public Task<bool> TryRotateAsync(RefreshToken current, RefreshToken replacement, DateTime now, CancellationToken cancellationToken) =>
        OperationLog.RunAsync(logger, "RefreshTokenRepository.TryRotateAsync",
            () => inner.TryRotateAsync(current, replacement, now, cancellationToken), cancellationToken, LogLevel.Debug,
            statusCode: success => success ? 200 : 409);

    public Task RevokeFamilyAsync(string userId, Guid familyId, DateTime now, CancellationToken cancellationToken) =>
        OperationLog.RunAsync(logger, "RefreshTokenRepository.RevokeFamilyAsync",
            () => inner.RevokeFamilyAsync(userId, familyId, now, cancellationToken), cancellationToken, LogLevel.Debug);
}
