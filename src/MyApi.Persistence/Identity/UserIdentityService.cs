using System.Security.Claims;

namespace MyApi.Persistence.Identity;

/// <summary>Adapts ASP.NET Core Identity and its persisted accounts to application contracts.</summary>
internal sealed class UserIdentityService(
    UserManager<ApplicationUser> users,
    SignInManager<ApplicationUser> signIn,
    RoleManager<IdentityRole> roles) : IUserIdentityService
{
    public async Task<User?> FindByIdAsync(string userId) => (await users.FindByIdAsync(userId))?.ToDomain();
    public async Task<User?> FindByEmailAsync(string email) => (await users.FindByEmailAsync(email))?.ToDomain();

    public async Task<List<User>> GetUsersAsync(CancellationToken cancellationToken = default) =>
        (await users.Users.AsNoTracking().OrderBy(user => user.FullName).ThenBy(user => user.Email)
            .ToListAsync(cancellationToken)).Select(account => account.ToDomain()).ToList();

    public async Task<IdentityOperationResult> CreateAsync(User user, string password)
    {
        var account = new ApplicationUser
        {
            Id = user.Id,
            FullName = user.FullName,
            UserName = user.UserName,
            Email = user.Email,
            PhoneNumber = user.PhoneNumber,
            EmailConfirmed = user.EmailConfirmed,
            PhoneNumberConfirmed = user.PhoneNumberConfirmed
        };
        IdentityResult result = await users.CreateAsync(account, password);
        user.ConcurrencyStamp = account.ConcurrencyStamp;
        return Map(result);
    }

    public async Task<IdentityOperationResult> UpdateAsync(User user)
    {
        ApplicationUser account = await GetAccountAsync(user);
        account.FullName = user.FullName;
        account.PhoneNumber = user.PhoneNumber;
        account.PhoneNumberConfirmed = user.PhoneNumberConfirmed;
        IdentityResult result = await users.UpdateAsync(account);
        user.ConcurrencyStamp = account.ConcurrencyStamp;
        return Map(result);
    }

    public async Task<IdentityOperationResult> DeleteAsync(User user) =>
        Map(await users.DeleteAsync(await GetAccountAsync(user)));

    public async Task<IdentityOperationResult> AddToRoleAsync(User user, string role)
    {
        ApplicationUser account = await GetAccountAsync(user);
        IdentityResult result = await users.AddToRoleAsync(account, role);
        user.ConcurrencyStamp = account.ConcurrencyStamp;
        return Map(result);
    }

    public Task<bool> RoleExistsAsync(string role) => roles.RoleExistsAsync(role);
    public async Task<bool> IsLockedOutAsync(User user) => await users.IsLockedOutAsync(await GetAccountAsync(user));

    public async Task<PasswordSignInResult> CheckPasswordSignInAsync(User user, string password, bool lockoutOnFailure)
    {
        var result = await signIn.CheckPasswordSignInAsync(await GetAccountAsync(user), password, lockoutOnFailure);
        return new PasswordSignInResult(result.Succeeded, result.IsLockedOut);
    }

    public async Task<IList<string>> GetRolesAsync(User user) => await users.GetRolesAsync(await GetAccountAsync(user));
    public async Task<IList<Claim>> GetClaimsAsync(User user) => await users.GetClaimsAsync(await GetAccountAsync(user));

    public async Task<IList<Claim>?> GetRoleClaimsAsync(string roleName)
    {
        IdentityRole? role = await roles.FindByNameAsync(roleName);
        return role is null ? null : await roles.GetClaimsAsync(role);
    }

    private async Task<ApplicationUser> GetAccountAsync(User user) =>
        await users.FindByIdAsync(user.Id) ?? throw new InvalidOperationException("The user account no longer exists.");

    private static IdentityOperationResult Map(IdentityResult result) => new(result.Succeeded,
        result.Errors.Select(error => new IdentityOperationError(error.Code, error.Description)).ToArray());
}
