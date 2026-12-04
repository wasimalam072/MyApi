using System.Security.Claims;
using Microsoft.Extensions.Logging.Abstractions;
using TestOptions = Microsoft.Extensions.Options.Options;
using MyApi.Application.Abstractions.Identity;
using MyApi.Application.Features.Auth;
using MyApi.Application.Features.Permissions;
using MyApi.Domain.Constants;
using MyApi.Domain.Entities;
using MyApi.Infrastructure.Authentication;
using MyApi.Infrastructure.Configuration;
using MyApi.Application.Abstractions.Persistence;

namespace MyApi.Tests;

internal sealed class AuthTestContext : IDisposable
{
    public TestIdentityService Identity { get; } = new();
    public TestUsers Users => Identity.Users;
    public TestRoles Roles => Identity.Roles;
    public TestSignIn SignIn => Identity.SignIn;
    public PermissionService Permissions { get; }
    public AuthService Service { get; }
    public TestRefreshTokens RefreshTokens { get; } = new();
    public JwtSettings Jwt { get; } = new()
    {
        Key = "unit-test-signing-key-with-at-least-32-characters",
        Issuer = "MyApi.Tests", Audience = "MyApi.Tests", ExpirationMinutes = 15
    };

    public AuthTestContext()
    {
        Permissions = new PermissionService(Identity, NullLogger<PermissionService>.Instance);
        Service = new AuthService(Identity, new TokenService(TestOptions.Create(Jwt), TimeProvider.System),
            Permissions, NullLogger<AuthService>.Instance, RefreshTokens, TimeProvider.System);
    }

    public void Dispose() { }
}

internal sealed class TestRefreshTokens : IRefreshTokenRepository
{
    public List<RefreshToken> Tokens { get; } = [];

    public Task<RefreshToken?> FindByHashAsync(string hash, CancellationToken cancellationToken) =>
        Task.FromResult(Tokens.SingleOrDefault(token => token.TokenHash == hash));

    public Task<bool> AddAsync(RefreshToken token, DateTime now, CancellationToken cancellationToken)
    {
        token.Id = Tokens.Count + 1;
        Tokens.Add(token);
        return Task.FromResult(true);
    }

    public Task<bool> TryRotateAsync(RefreshToken current, RefreshToken replacement, DateTime now, CancellationToken cancellationToken)
    {
        if (current.RevokedAtUtc is not null || current.ExpiresAtUtc <= now) return Task.FromResult(false);
        current.RevokedAtUtc = now;
        current.ReplacedByTokenHash = replacement.TokenHash;
        return AddAsync(replacement, now, cancellationToken);
    }

    public Task RevokeFamilyAsync(string userId, Guid familyId, DateTime now, CancellationToken cancellationToken)
    {
        foreach (var token in Tokens.Where(token => token.UserId == userId && token.FamilyId == familyId))
            token.RevokedAtUtc ??= now;
        return Task.CompletedTask;
    }
}

// Application tests supply the identity port directly; no framework stores are needed.
internal sealed class TestIdentityService : IUserIdentityService
{
    public TestUsers Users { get; } = new();
    public TestRoles Roles { get; } = new();
    public TestSignIn SignIn { get; } = new();

    public Task<User?> FindByIdAsync(string userId) => Task.FromResult(Users.User);
    public Task<User?> FindByEmailAsync(string email)
    {
        Users.SearchedEmail = email;
        return Task.FromResult(Users.User);
    }

    public Task<IdentityOperationResult> CreateAsync(User user, string password)
    {
        Users.CreatedUser = user;
        return Task.FromResult(Users.CreationResult);
    }

    public Task<IdentityOperationResult> AddToRoleAsync(User user, string role)
    {
        Users.AssignedRole = role;
        return Task.FromResult(Users.RoleResult);
    }

    public Task<IdentityOperationResult> DeleteAsync(User user)
    {
        Users.DeletedUser = user;
        return Task.FromResult(IdentityOperationResult.Success);
    }

    public Task<bool> RoleExistsAsync(string role) => Task.FromResult(Roles.DefaultRoleExists);
    public Task<bool> IsLockedOutAsync(User user) => Task.FromResult(Users.LockedOut);
    public Task<IList<string>> GetRolesAsync(User user)
    {
        Users.RoleQueries++;
        return Task.FromResult(Users.RoleNames);
    }

    public Task<IList<Claim>> GetClaimsAsync(User user)
    {
        Users.ClaimQueries++;
        return Task.FromResult(Users.Claims);
    }

    public Task<IList<Claim>?> GetRoleClaimsAsync(string roleName)
    {
        Roles.RoleQueries++;
        Role? role = Roles.RolesByName.GetValueOrDefault(roleName);
        if (role is null) return Task.FromResult<IList<Claim>?>(null);
        Roles.ClaimQueries++;
        return Task.FromResult<IList<Claim>?>(Roles.Claims[role.Id]);
    }

    public Task<PasswordSignInResult> CheckPasswordSignInAsync(User user, string password, bool lockoutOnFailure)
    {
        SignIn.Checks++;
        SignIn.LockoutOnFailure = lockoutOnFailure;
        return Task.FromResult(SignIn.Result);
    }

    public Task<List<User>> GetUsersAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
    public Task<IdentityOperationResult> UpdateAsync(User user) => throw new NotSupportedException();
}

internal sealed class TestUsers
{
    public User? User { get; set; }
    public User? CreatedUser { get; set; }
    public User? DeletedUser { get; set; }
    public string? SearchedEmail { get; set; }
    public string? AssignedRole { get; set; }
    public bool LockedOut { get; set; }
    public IdentityOperationResult CreationResult { get; set; } = IdentityOperationResult.Success;
    public IdentityOperationResult RoleResult { get; set; } = IdentityOperationResult.Success;
    public IList<string> RoleNames { get; set; } = [ApplicationRoles.User];
    public IList<Claim> Claims { get; set; } = [];
    public int RoleQueries { get; set; }
    public int ClaimQueries { get; set; }
}

internal sealed class TestRoles
{
    public bool DefaultRoleExists { get; set; } = true;
    public Dictionary<string, Role> RolesByName { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, IList<Claim>> Claims { get; } = new();
    public int RoleQueries { get; set; }
    public int ClaimQueries { get; set; }

    public TestRoles()
    {
        var role = new Role("user-role", ApplicationRoles.User);
        RolesByName.Add(ApplicationRoles.User, role);
        Claims.Add(role.Id, []);
    }
}

internal sealed class TestSignIn
{
    public PasswordSignInResult Result { get; set; } = PasswordSignInResult.Success;
    public int Checks { get; set; }
    public bool LockoutOnFailure { get; set; }
}
