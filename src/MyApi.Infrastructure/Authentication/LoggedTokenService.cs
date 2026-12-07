using Microsoft.Extensions.Logging;
using MyApi.Application.Common.Logging;

namespace MyApi.Infrastructure.Authentication;

internal sealed class LoggedTokenService(TokenService inner, ILogger<TokenService> logger) : ITokenService
{
    public TokenResult CreateAccessToken(User user, IReadOnlyList<string> roles, IReadOnlyList<string> permissions) =>
        OperationLog.Run(logger, "TokenService.CreateAccessToken", () => inner.CreateAccessToken(user, roles, permissions));
    public RefreshTokenResult CreateRefreshToken() =>
        OperationLog.Run(logger, "TokenService.CreateRefreshToken", inner.CreateRefreshToken);
    public string HashRefreshToken(string token) =>
        OperationLog.Run(logger, "TokenService.HashRefreshToken", () => inner.HashRefreshToken(token));
}
