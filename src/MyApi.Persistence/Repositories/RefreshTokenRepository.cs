namespace MyApi.Persistence.Repositories;

internal sealed class RefreshTokenRepository(ApplicationDbContext database) : IRefreshTokenRepository
{
    public Task<RefreshToken?> FindByHashAsync(string hash, CancellationToken cancellationToken) =>
        database.Set<RefreshToken>().AsNoTracking()
            .SingleOrDefaultAsync(token => token.TokenHash == hash, cancellationToken);

    public async Task<bool> AddAsync(RefreshToken token, DateTime now, CancellationToken cancellationToken)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        if (!await LockUserAsync(token.UserId, cancellationToken) ||
            !await CanIssueAsync(token, now, cancellationToken)) return false;
        database.Add(token);
        await database.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    public async Task<bool> TryRotateAsync(RefreshToken current, RefreshToken replacement, DateTime now,
        CancellationToken cancellationToken)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        if (!await LockUserAsync(current.UserId, cancellationToken) ||
            !await CanIssueAsync(current, now, cancellationToken)) return false;

        int consumed = await database.Set<RefreshToken>()
            .Where(token => token.Id == current.Id && token.RevokedAtUtc == null && token.ExpiresAtUtc > now)
            .ExecuteUpdateAsync(update => update
                .SetProperty(token => token.RevokedAtUtc, now)
                .SetProperty(token => token.ReplacedByTokenHash, replacement.TokenHash), cancellationToken);
        if (consumed != 1) return false;

        database.Add(replacement);
        await database.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    public async Task RevokeFamilyAsync(string userId, Guid familyId, DateTime now,
        CancellationToken cancellationToken)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        if (!await LockUserAsync(userId, cancellationToken)) return;
        await database.Set<RefreshToken>()
            .Where(token => token.UserId == userId && token.FamilyId == familyId && token.RevokedAtUtc == null)
            .ExecuteUpdateAsync(update => update.SetProperty(token => token.RevokedAtUtc, now), cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    // A no-op UPDATE takes the same database write lock for issuance, rotation, and
    // revocation. It changes neither the security stamp nor Identity's concurrency
    // stamp. The lock lasts until commit and works across API instances; an in-memory
    // lock cannot prevent a concurrent rotation from escaping family revocation.
    private async Task<bool> LockUserAsync(string userId, CancellationToken cancellationToken) =>
        await database.Users.Where(user => user.Id == userId)
            .ExecuteUpdateAsync(update => update.SetProperty(user => user.SecurityStamp,
                user => user.SecurityStamp), cancellationToken) == 1;

    private async Task<bool> CanIssueAsync(RefreshToken token, DateTime now, CancellationToken cancellationToken)
    {
        var account = await database.Users.AsNoTracking().Where(user => user.Id == token.UserId)
            .Select(user => new { user.SecurityStamp, user.LockoutEnabled, user.LockoutEnd })
            .SingleOrDefaultAsync(cancellationToken);
        return account is not null && account.SecurityStamp == token.SecurityStamp &&
            (!account.LockoutEnabled || account.LockoutEnd is null || account.LockoutEnd <= new DateTimeOffset(now));
    }
}
