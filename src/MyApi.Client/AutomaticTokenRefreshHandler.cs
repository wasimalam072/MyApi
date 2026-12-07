using System.Net;
using System.Net.Http.Headers;
using Microsoft.Extensions.Logging;
using MyApi.Application.Common.Logging;

namespace MyApi.Client;

internal sealed class AutomaticTokenRefreshHandler(MyApiClient client, MyApiClientOptions options,
    ILogger<MyApiClient> logger) : DelegatingHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
        OperationLog.RunAsync(logger, "AutomaticTokenRefreshHandler.SendAsync", () => SendCoreAsync(request, cancellationToken),
            cancellationToken, statusCode: response => (int)response.StatusCode, includeException: true);

    private async Task<HttpResponseMessage> SendCoreAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Uri uri = request.RequestUri ?? throw new InvalidOperationException("A request URI is required.");
        if (!uri.IsAbsoluteUri || uri.Scheme != options.BaseAddress.Scheme || uri.Host != options.BaseAddress.Host ||
            uri.Port != options.BaseAddress.Port || !string.IsNullOrEmpty(uri.UserInfo))
            throw new InvalidOperationException("Authenticated requests must target the configured API origin.");

        var session = await client.GetSessionAsync(cancellationToken);
        request.Headers.Remove(options.ApiKeyHeaderName);
        request.Headers.Add(options.ApiKeyHeaderName, options.ApiKey);
        request.Headers.Authorization = session is null ? null : new AuthenticationHeaderValue("Bearer", session.Tokens.AccessToken);

        // Buffer before sending: a stream may be exhausted after the first attempt.
        // The bound prevents accidentally buffering an unbounded upload in memory.
        if (session is not null && request.Content is not null)
            await request.Content.LoadIntoBufferAsync(options.MaxRetryBodyBytes, cancellationToken);

        var response = await base.SendAsync(request, cancellationToken);
        if (session is null || response.StatusCode != HttpStatusCode.Unauthorized ||
            !response.Headers.WwwAuthenticate.Any(challenge =>
                challenge.Scheme.Equals("Bearer", StringComparison.OrdinalIgnoreCase) &&
                challenge.Parameter?.Contains("error=\"invalid_token\"", StringComparison.Ordinal) == true)) return response;

        MyApiClient.TokenSession? renewed;
        try { renewed = await client.RefreshAsync(session, cancellationToken); }
        catch { response.Dispose(); throw; }
        if (renewed is null) return response;
        response.Dispose();

        using var retry = new HttpRequestMessage(request.Method, request.RequestUri)
        {
            Version = request.Version, VersionPolicy = request.VersionPolicy
        };
        foreach (var header in request.Headers) retry.Headers.TryAddWithoutValidation(header.Key, header.Value);
        foreach (var option in request.Options) retry.Options.Set(new HttpRequestOptionsKey<object?>(option.Key), option.Value);
        if (request.Content is not null)
        {
            retry.Content = new ByteArrayContent(await request.Content.ReadAsByteArrayAsync(cancellationToken));
            foreach (var header in request.Content.Headers) retry.Content.Headers.TryAddWithoutValidation(header.Key, header.Value);
        }
        retry.Headers.Authorization = new AuthenticationHeaderValue("Bearer", renewed.Tokens.AccessToken);
        // Call the next handler directly, so a second 401 cannot start a retry loop.
        return await base.SendAsync(retry, cancellationToken);
    }
}
