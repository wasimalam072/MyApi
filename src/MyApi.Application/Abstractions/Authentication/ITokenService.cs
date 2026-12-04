namespace MyApi.Application.Abstractions.Authentication;

public interface ITokenService
{
    RefreshTokenResult CreateRefreshToken();
    string HashRefreshToken(string token);

    /// <summary>
    /// Signs a token without database access, using the same roles and permissions as the login response.
    /// </summary>
    TokenResult CreateAccessToken(
        User user,
        IReadOnlyList<string> roles,
        IReadOnlyList<string> permissions);
}
