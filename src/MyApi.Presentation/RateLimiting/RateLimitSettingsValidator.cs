namespace MyApi.Presentation.RateLimiting;

internal sealed class RateLimitSettingsValidator : IValidateOptions<RateLimitSettings>
{
    public ValidateOptionsResult Validate(string? name, RateLimitSettings options)
    {
        var errors = new List<string>();
        ValidateBucket(options.Api, nameof(options.Api));
        ValidateBucket(options.Authentication, nameof(options.Authentication));
        ValidateBucket(options.TokenRenewal, nameof(options.TokenRenewal));
        return errors.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(errors);

        void ValidateBucket(TokenBucketSettings? bucket, string section)
        {
            string prefix = $"{RateLimitSettings.SectionName}:{section}";
            if (bucket is null)
            {
                errors.Add($"{prefix} is required.");
                return;
            }
            if (bucket.TokenLimit is < 1 or > 1_000_000)
                errors.Add($"{prefix}:TokenLimit must be between 1 and 1000000.");
            if (bucket.TokensPerPeriod < 1 || bucket.TokensPerPeriod > bucket.TokenLimit)
                errors.Add($"{prefix}:TokensPerPeriod must be between 1 and TokenLimit.");
            if (bucket.ReplenishmentPeriodSeconds is < 1 or > 86_400)
                errors.Add($"{prefix}:ReplenishmentPeriodSeconds must be between 1 and 86400.");
        }
    }
}
