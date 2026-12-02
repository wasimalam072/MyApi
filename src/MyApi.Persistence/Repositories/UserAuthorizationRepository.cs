namespace MyApi.Persistence.Repositories;

internal sealed class UserAuthorizationRepository(ApplicationDbContext database) : IUserAuthorizationRepository
{
    public async Task<User?> FindUserAsync(string userId, CancellationToken cancellationToken) =>
        (await database.Users.AsNoTracking().SingleOrDefaultAsync(user => user.Id == userId, cancellationToken))?.ToDomain();

    public Task<string[]> GetRoleNamesAsync(string userId, CancellationToken cancellationToken) => (
        from membership in database.UserRoles.AsNoTracking()
        join role in database.Roles.AsNoTracking() on membership.RoleId equals role.Id
        where membership.UserId == userId
        orderby role.Name
        select role.Name!).ToArrayAsync(cancellationToken);

    public Task<string[]> GetRoleIdsAsync(string userId, CancellationToken cancellationToken) =>
        database.UserRoles.AsNoTracking().Where(membership => membership.UserId == userId)
            .Select(membership => membership.RoleId).ToArrayAsync(cancellationToken);

    public async Task<IReadOnlyList<Role>> GetRolesAsync(CancellationToken cancellationToken) =>
        await database.Roles.AsNoTracking().Select(role => new Role(role.Id, role.Name)).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<RolePermission>> GetRolePermissionsAsync(CancellationToken cancellationToken) => await (
        from claim in database.RoleClaims.AsNoTracking()
        join role in database.Roles.AsNoTracking() on claim.RoleId equals role.Id
        where claim.ClaimType == CustomClaimTypes.Permission && role.Name != null
        select new RolePermission(role.Name!, claim.ClaimValue)).ToListAsync(cancellationToken);

    public Task<string[]> GetAssignedPermissionsAsync(string userId, CancellationToken cancellationToken) =>
        database.UserClaims.AsNoTracking()
            .Where(claim => claim.UserId == userId && claim.ClaimType == CustomClaimTypes.Permission)
            .Select(claim => claim.ClaimValue!).ToArrayAsync(cancellationToken);

    public Task<string[]> GetInheritedPermissionsAsync(string userId, CancellationToken cancellationToken) => (
        from membership in database.UserRoles.AsNoTracking()
        join claim in database.RoleClaims.AsNoTracking() on membership.RoleId equals claim.RoleId
        where membership.UserId == userId && claim.ClaimType == CustomClaimTypes.Permission
        select claim.ClaimValue!).ToArrayAsync(cancellationToken);

    public async Task<bool> ReplacePermissionsAsync(
        User user, IReadOnlyCollection<string> permissions, CancellationToken cancellationToken)
    {
        ApplicationUser? account = await PrepareUpdateAsync(user, cancellationToken);
        if (account is null) return false;

        var claims = await database.UserClaims
            .Where(claim => claim.UserId == user.Id && claim.ClaimType == CustomClaimTypes.Permission)
            .ToListAsync(cancellationToken);
        database.UserClaims.RemoveRange(claims);
        database.UserClaims.AddRange(permissions.Select(permission => new IdentityUserClaim<string>
        {
            UserId = user.Id, ClaimType = CustomClaimTypes.Permission, ClaimValue = permission
        }));

        try
        {
            // Claim replacements and the version check share one SaveChanges transaction.
            await database.SaveChangesAsync(cancellationToken);
            user.ConcurrencyStamp = account.ConcurrencyStamp;
            return true;
        }
        catch (DbUpdateConcurrencyException)
        {
            database.ChangeTracker.Clear();
            return false;
        }
    }

    public async Task<bool> ReplaceRolesAsync(
        User user, IReadOnlyCollection<string> roleIds, CancellationToken cancellationToken)
    {
        ApplicationUser? account = await PrepareUpdateAsync(user, cancellationToken);
        if (account is null) return false;
        var memberships = await database.UserRoles.Where(membership => membership.UserId == user.Id)
            .ToListAsync(cancellationToken);
        var currentRoleIds = memberships.Select(membership => membership.RoleId).ToHashSet(StringComparer.Ordinal);

        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            // Claim the version before inserting memberships so competing identical grants
            // produce a concurrency conflict instead of a duplicate-key error.
            await database.SaveChangesAsync(cancellationToken);
            database.UserRoles.RemoveRange(memberships.Where(membership => !roleIds.Contains(membership.RoleId)));
            database.UserRoles.AddRange(roleIds.Except(currentRoleIds).Select(roleId => new IdentityUserRole<string>
            {
                UserId = user.Id, RoleId = roleId
            }));
            await database.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            user.ConcurrencyStamp = account.ConcurrencyStamp;
            return true;
        }
        catch (DbUpdateConcurrencyException)
        {
            await transaction.RollbackAsync(cancellationToken);
            database.ChangeTracker.Clear();
            return false;
        }
    }

    private async Task<ApplicationUser?> PrepareUpdateAsync(User user, CancellationToken cancellationToken)
    {
        ApplicationUser? account = await database.Users.SingleOrDefaultAsync(account => account.Id == user.Id, cancellationToken);
        if (account is null) return null;
        // The version belongs to the snapshot validated by the application, even if
        // authentication has already tracked this account in the current scope.
        database.Entry(account).Property(account => account.ConcurrencyStamp).OriginalValue = user.ConcurrencyStamp;
        account.ConcurrencyStamp = Guid.NewGuid().ToString();
        return account;
    }
}
