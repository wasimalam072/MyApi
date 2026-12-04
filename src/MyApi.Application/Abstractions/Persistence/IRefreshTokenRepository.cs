namespace MyApi.Application.Abstractions.Persistence;

public interface IRefreshTokenRepository
{
    Task<RefreshToken?> FindByHashAsync(string hash, CancellationToken cancellationToken);
    Task<bool> AddAsync(RefreshToken token, DateTime now, CancellationToken cancellationToken);

    /// <summary>Consumes the old token and inserts its replacement in one transaction.</summary>
    Task<bool> TryRotateAsync(RefreshToken current, RefreshToken replacement, DateTime now,
        CancellationToken cancellationToken);

    /// <summary>Serializes with rotation so no active descendant survives revocation.</summary>
    Task RevokeFamilyAsync(string userId, Guid familyId, DateTime now, CancellationToken cancellationToken);
}
