namespace MyApi.Application.Abstractions.Identity;

/// <summary>Account operations supplied by an identity provider.</summary>
public interface IUserIdentityService
{
    Task<User?> FindByIdAsync(string userId);
    Task<User?> FindByEmailAsync(string email);
    Task<List<User>> GetUsersAsync(CancellationToken cancellationToken = default);
    Task<IdentityOperationResult> CreateAsync(User user, string password);
    Task<IdentityOperationResult> UpdateAsync(User user);
    Task<IdentityOperationResult> DeleteAsync(User user);
    Task<IdentityOperationResult> AddToRoleAsync(User user, string role);
    Task<bool> RoleExistsAsync(string role);
    Task<bool> IsLockedOutAsync(User user);
    Task<PasswordSignInResult> CheckPasswordSignInAsync(User user, string password, bool lockoutOnFailure);
    Task<IList<string>> GetRolesAsync(User user);
    Task<IList<Claim>> GetClaimsAsync(User user);
    Task<IList<Claim>?> GetRoleClaimsAsync(string roleName);
}
