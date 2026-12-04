namespace MyApi.Application.Features.Auth;

/// <summary>
/// Defines account registration, password authentication, renewal, and revocation.
/// Use one dependency-injection scope per request and await operations sequentially.
/// </summary>
public interface IAuthService
{
    Task<ApiResponse<LoginResponse>> RefreshAsync(RefreshTokenRequest request,
        CancellationToken cancellationToken = default);

    Task<ApiResponse<object>> RevokeAsync(RefreshTokenRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Registers a new application user.
    /// </summary>
    Task<ApiResponse<RegisterResponse>> RegisterAsync(
        RegisterRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Authenticates a user and returns login information
    /// including the access and refresh tokens.
    /// </summary>
    Task<ApiResponse<LoginResponse>> LoginAsync(
        LoginRequest request,
        CancellationToken cancellationToken = default);
}
