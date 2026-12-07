namespace MyApi.Infrastructure.Configuration;

/// <summary>
/// Binds the merged Jwt configuration section. Common values come from appsettings.json;
/// environment-specific files and secret providers can override individual properties.
/// Both token creation and bearer validation consume IOptions&lt;JwtSettings&gt;.
/// </summary>
public sealed class JwtSettings
{
    public const string SectionName = "Jwt";
    public string Key { get; init; } = string.Empty;
    public string Issuer { get; init; } = string.Empty;
    public string Audience { get; init; } = string.Empty;
    public int ExpirationMinutes { get; init; } = 15;
    public int RefreshTokenExpirationDays { get; init; } = 7;
}
