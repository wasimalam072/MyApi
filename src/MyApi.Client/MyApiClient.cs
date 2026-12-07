using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using MyApi.Application.Common;
using MyApi.Application.Common.Logging;
using MyApi.Application.Contracts.Auth;

namespace MyApi.Client;

/// <summary>
/// One instance per end-user login session. Tokens stay in memory; never share an
/// instance across users. The supplied HttpClients must disable automatic redirects.
/// </summary>
public sealed class MyApiClient : IDisposable
{
    private readonly HttpClient _authentication;
    private readonly MyApiClientOptions _options;
    private readonly TimeProvider _clock;
    private readonly ILogger<MyApiClient> _logger;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private TokenSession? _session;
    private DateTimeOffset? _refreshRetryAtUtc;

    public HttpClient Api { get; }
    public bool IsAuthenticated => Volatile.Read(ref _session) is not null;

    /// <summary>Owns the supplied transport and authentication client; factory handlers retain their pooled lifetime.</summary>
    public MyApiClient(HttpMessageHandler transport, HttpClient authentication, MyApiClientOptions options,
        TimeProvider? clock = null, ILogger<MyApiClient>? logger = null)
    {
        options.Validate();
        // Snapshot options so later changes cannot redirect a session's credentials.
        _options = new MyApiClientOptions
        {
            BaseAddress = options.BaseAddress, ApiKey = options.ApiKey, ApiKeyHeaderName = options.ApiKeyHeaderName,
            RefreshBeforeExpiry = options.RefreshBeforeExpiry, MaxRetryBodyBytes = options.MaxRetryBodyBytes
        };
        _authentication = authentication;
        _clock = clock ?? TimeProvider.System;
        _logger = logger ?? NullLogger<MyApiClient>.Instance;
        Api = new HttpClient(new AutomaticTokenRefreshHandler(this, _options, _logger)
        {
            InnerHandler = transport
        }) { BaseAddress = _options.BaseAddress };
    }

    public Task<ApiResponse<RegisterResponse>> RegisterAsync(RegisterRequest request,
        CancellationToken cancellationToken = default) =>
        OperationLog.RunApiAsync(_logger, "MyApiClient.RegisterAsync",
            () => PostAsync<RegisterResponse>("Register", request, cancellationToken), cancellationToken, includeException: true);

    public Task<ApiResponse<LoginResponse>> LoginAsync(LoginRequest request, CancellationToken cancellationToken = default) =>
        OperationLog.RunApiAsync(_logger, "MyApiClient.LoginAsync", () => LoginCoreAsync(request, cancellationToken),
            cancellationToken, includeException: true);

    private async Task<ApiResponse<LoginResponse>> LoginCoreAsync(LoginRequest request, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var response = await PostAsync<LoginResponse>("Login", request, cancellationToken);
            Volatile.Write(ref _session, response.Success && response.Data is not null
                ? new TokenSession(response.Data, Guid.NewGuid()) : null);
            _refreshRetryAtUtc = null;
            return response;
        }
        finally { _gate.Release(); }
    }

    public Task LogoutAsync(CancellationToken cancellationToken = default) =>
        OperationLog.RunAsync(_logger, "MyApiClient.LogoutAsync", () => LogoutCoreAsync(cancellationToken),
            cancellationToken, includeException: true);

    private async Task LogoutCoreAsync(CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var session = _session;
            if (session is not null)
            {
                var response = await PostAsync<object>("Revoke",
                    new RefreshTokenRequest { RefreshToken = session.Tokens.RefreshToken }, cancellationToken);
                if (!response.Success) throw new HttpRequestException("Remote logout failed.", null,
                    (HttpStatusCode)response.StatusCode);
            }
        }
        finally
        {
            Volatile.Write(ref _session, null);
            _refreshRetryAtUtc = null;
            _gate.Release();
        }
    }

    internal async Task<TokenSession?> GetSessionAsync(CancellationToken cancellationToken)
    {
        var session = Volatile.Read(ref _session);
        if (session is null || session.Tokens.AccessTokenExpiresAtUtc >
            _clock.GetUtcNow().UtcDateTime + _options.RefreshBeforeExpiry) return session;
        return await RefreshAsync(session, cancellationToken);
    }

    internal Task<TokenSession?> RefreshAsync(TokenSession rejected, CancellationToken cancellationToken) =>
        OperationLog.RunAsync(_logger, "MyApiClient.RefreshAsync", () => RefreshCoreAsync(rejected, cancellationToken),
            cancellationToken, statusCode: session => session is null ? 401 : 200);

    private async Task<TokenSession?> RefreshCoreAsync(TokenSession rejected, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var current = _session;
            // A request started under one login must never be replayed as another user.
            if (current is null || current.LoginId != rejected.LoginId) return null;
            if (!ReferenceEquals(current, rejected)) return current;
            if (current.Tokens.RefreshTokenExpiresAtUtc <= _clock.GetUtcNow().UtcDateTime)
            {
                Volatile.Write(ref _session, null);
                return null;
            }
            DateTimeOffset now = _clock.GetUtcNow();
            if (_refreshRetryAtUtc is { } retryAt && retryAt > now)
                throw new RateLimitExceededException(retryAt - now);

            try
            {
                var response = await PostAsync<LoginResponse>("Refresh",
                    new RefreshTokenRequest { RefreshToken = current.Tokens.RefreshToken }, cancellationToken);
                if (!response.Success)
                {
                    Volatile.Write(ref _session, null);
                    if (response.StatusCode == 401) return null;
                    throw new HttpRequestException("Token renewal failed.", null, (HttpStatusCode)response.StatusCode);
                }
                var renewed = new TokenSession(response.Data ?? throw new InvalidOperationException(
                    "The token response contains no data."), current.LoginId);
                Volatile.Write(ref _session, renewed);
                _refreshRetryAtUtc = null;
                return renewed;
            }
            catch (RateLimitExceededException exception)
            {
                // A 429 is rejected before rotation; the current credential is
                // still usable. Suppress other waiting callers until Retry-After.
                _refreshRetryAtUtc = _clock.GetUtcNow() +
                    (exception.RetryAfter is { } delay && delay > TimeSpan.Zero ? delay : TimeSpan.FromSeconds(1));
                _logger.LogWarning("Token refresh rate limited; retry permitted at {RetryAtUtc}.", _refreshRetryAtUtc);
                throw;
            }
            catch
            {
                // A timeout/cancellation can occur after the server consumes the token.
                // Never automatically resubmit an ambiguously consumed credential.
                Volatile.Write(ref _session, null);
                _logger.LogWarning("Session cleared after an unsuccessful token renewal.");
                throw;
            }
        }
        finally { _gate.Release(); }
    }

    private Task<ApiResponse<T>> PostAsync<T>(string action, object body, CancellationToken cancellationToken) =>
        OperationLog.RunApiAsync(_logger, $"MyApiClient.Post{action}Async",
            () => PostCoreAsync<T>(action, body, cancellationToken), cancellationToken, LogLevel.Debug);

    private async Task<ApiResponse<T>> PostCoreAsync<T>(string action, object body, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(_options.BaseAddress, $"api/v1/auth/{action}"))
        {
            Content = JsonContent.Create(body)
        };
        request.Headers.Add(_options.ApiKeyHeaderName, _options.ApiKey);
        using var response = await _authentication.SendAsync(request, cancellationToken);
        if (response.StatusCode == HttpStatusCode.TooManyRequests)
        {
            TimeSpan? retryAfter = response.Headers.RetryAfter?.Delta;
            if (retryAfter is null && response.Headers.RetryAfter?.Date is { } date)
                retryAfter = date - _clock.GetUtcNow();
            if (retryAfter < TimeSpan.Zero) retryAfter = TimeSpan.Zero;
            throw new RateLimitExceededException(retryAfter);
        }
        var result = await response.Content.ReadFromJsonAsync<ApiResponse<T>>(cancellationToken);
        if (result is null || result.StatusCode != (int)response.StatusCode)
            throw new HttpRequestException("Unexpected authentication response.", null, response.StatusCode);
        return result;
    }

    public void Dispose()
    {
        Volatile.Write(ref _session, null);
        Api.Dispose();
        _authentication.Dispose();
        _gate.Dispose();
    }

    internal sealed class TokenSession(LoginResponse tokens, Guid loginId)
    {
        public LoginResponse Tokens { get; } = tokens;
        public Guid LoginId { get; } = loginId;
    }

}
