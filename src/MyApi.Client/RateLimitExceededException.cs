using System.Net;

namespace MyApi.Client;

/// <summary>An authentication request was throttled before the API processed it.</summary>
public sealed class RateLimitExceededException(TimeSpan? retryAfter)
    : HttpRequestException("Too many requests. Wait before trying again.", null, HttpStatusCode.TooManyRequests)
{
    public TimeSpan? RetryAfter { get; } = retryAfter;
}
