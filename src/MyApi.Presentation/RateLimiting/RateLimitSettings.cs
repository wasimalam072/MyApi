namespace MyApi.Presentation.RateLimiting;

public sealed class RateLimitSettings
{
    public const string SectionName = "RateLimiting";
    public bool Enabled { get; init; } = true;
    public TokenBucketSettings Api { get; init; } = new() { TokenLimit = 120, TokensPerPeriod = 60 };
    public TokenBucketSettings Authentication { get; init; } = new() { TokenLimit = 10, TokensPerPeriod = 5 };
    public TokenBucketSettings TokenRenewal { get; init; } = new() { TokenLimit = 30, TokensPerPeriod = 15 };
}

public sealed class TokenBucketSettings
{
    public int TokenLimit { get; init; }
    public int TokensPerPeriod { get; init; }
    public int ReplenishmentPeriodSeconds { get; init; } = 60;
}
