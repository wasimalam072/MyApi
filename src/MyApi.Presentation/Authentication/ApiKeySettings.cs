namespace MyApi.Presentation.Authentication;

/// <summary>
/// Configuration used to validate API-key requests.
/// Bound and validated during registration; consumed through IOptions&lt;ApiKeySettings&gt;.
/// </summary>
public sealed class ApiKeySettings
{
    public const string SectionName = "ApiKeyAuthentication";

    public string HeaderName { get; init; } = "ApiKey";

    public string Key { get; init; } = string.Empty;
}
