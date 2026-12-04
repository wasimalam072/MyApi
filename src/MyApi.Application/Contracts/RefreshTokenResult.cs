namespace MyApi.Application.Contracts;

// Do not log this object: Token is the credential sent only to the client.
public sealed class RefreshTokenResult
{
    public required string Token { get; init; }
    public required string TokenHash { get; init; }
    public required DateTime ExpiresAtUtc { get; init; }
}
