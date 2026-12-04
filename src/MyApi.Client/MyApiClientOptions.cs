namespace MyApi.Client;

public sealed class MyApiClientOptions
{
    public Uri BaseAddress { get; set; } = new("https://localhost:7142/");
    public string ApiKey { get; set; } = string.Empty;
    public string ApiKeyHeaderName { get; set; } = "ApiKey";
    public TimeSpan RefreshBeforeExpiry { get; set; } = TimeSpan.FromSeconds(30);
    public long MaxRetryBodyBytes { get; set; } = 10 * 1024 * 1024;

    internal void Validate()
    {
        if (!BaseAddress.IsAbsoluteUri || !string.IsNullOrEmpty(BaseAddress.UserInfo) ||
            !string.IsNullOrEmpty(BaseAddress.Query) || !string.IsNullOrEmpty(BaseAddress.Fragment) ||
            !BaseAddress.AbsolutePath.EndsWith('/') ||
            (BaseAddress.Scheme != Uri.UriSchemeHttps &&
             !(BaseAddress.Scheme == Uri.UriSchemeHttp && BaseAddress.IsLoopback)))
            throw new ArgumentException("Use an HTTPS base URL ending in '/'; HTTP is allowed only on loopback.");
        if (string.IsNullOrWhiteSpace(ApiKey) || ApiKey.Contains('\r') || ApiKey.Contains('\n'))
            throw new ArgumentException("An API key is required and must not contain newlines.");
        using var headers = new HttpRequestMessage();
        headers.Headers.Add(ApiKeyHeaderName, ApiKey);
        if (ApiKeyHeaderName.Equals("Authorization", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("The API-key header must differ from Authorization.");
        if (RefreshBeforeExpiry < TimeSpan.Zero || MaxRetryBodyBytes <= 0)
            throw new ArgumentOutOfRangeException(nameof(RefreshBeforeExpiry));
    }
}
