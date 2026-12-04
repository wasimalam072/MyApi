using Microsoft.AspNetCore.RateLimiting;
using MyApi.Presentation.RateLimiting;

namespace MyApi.Presentation.Controllers.Auth;

/// <summary>
/// Handles account registration, login, token renewal, and logout.
/// </summary>
[ApiController]
[Produces("application/json")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[ApiVersion(VersionValue.Version_1)]
[Route("api/v{version:apiVersion}/[controller]")]
public sealed class AuthController : ControllerBase
{
    private readonly IAuthService _authService;

    public AuthController(IAuthService authService)
    {
        _authService = authService;
    }

    /// <summary>
    /// Creates a new application user account.
    /// </summary>
    /// <param name="request">
    /// Registration information provided by the user.
    /// </param>
    /// <param name="cancellationToken">
    /// Cancels the request if the client disconnects
    /// or the request is aborted.
    /// </param>
    [AllowAnonymous]
    [HttpPost("[action]")]
    [EnableRateLimiting(RateLimitPolicies.Authentication)]
    [ProducesResponseType(typeof(ApiResponse<RegisterResponse>), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> Register([FromBody] RegisterRequest request, CancellationToken cancellationToken)
    {
        ApiResponse<RegisterResponse> response = await _authService.RegisterAsync(request, cancellationToken);

        return StatusCode(response.StatusCode, response);
    }

    /// <summary>
    /// Authenticates a registered user and returns
    /// an access/refresh token pair when authentication succeeds.
    /// </summary>
    /// <param name="request">
    /// User login credentials.
    /// </param>
    /// <param name="cancellationToken">
    /// Cancels the request if the client disconnects
    /// or the request is aborted.
    /// </param>
    [AllowAnonymous]
    [HttpPost("[action]")]
    [EnableRateLimiting(RateLimitPolicies.Authentication)]
    [ProducesResponseType(typeof(ApiResponse<LoginResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status423Locked)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> Login([FromBody] LoginRequest request, CancellationToken cancellationToken)
    {
        ApiResponse<LoginResponse> response = await _authService.LoginAsync(request, cancellationToken);

        return StatusCode(response.StatusCode, response);
    }

    /// <summary>Exchanges a single-use refresh token for a new token pair.</summary>
    [AllowAnonymous]
    [HttpPost("Refresh")]
    [EnableRateLimiting(RateLimitPolicies.TokenRenewal)]
    [ProducesResponseType(typeof(ApiResponse<LoginResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> Refresh([FromBody] RefreshTokenRequest request, CancellationToken cancellationToken)
    {
        ApiResponse<LoginResponse> response = await _authService.RefreshAsync(request, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }

    /// <summary>Revokes the refresh-token family for this login session.</summary>
    [AllowAnonymous]
    [HttpPost("Revoke")]
    [EnableRateLimiting(RateLimitPolicies.TokenRenewal)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> Revoke([FromBody] RefreshTokenRequest request, CancellationToken cancellationToken)
    {
        ApiResponse<object> response = await _authService.RevokeAsync(request, cancellationToken);
        return StatusCode(response.StatusCode, response);
    }
}
