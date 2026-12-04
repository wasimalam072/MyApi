namespace MyApi.Application.Features.Auth;

/// <summary>
/// Orchestrates registration, login, token renewal, and session revocation.
/// </summary>
public sealed class AuthService : IAuthService
{
    private const string DefaultRole = ApplicationRoles.User;
    private readonly IUserIdentityService _identityService;
    private readonly ITokenService _tokenService;
    private readonly IPermissionService _permissionService;
    private readonly ILogger<AuthService> _logger;
    private readonly IRefreshTokenRepository _refreshTokens;
    private readonly TimeProvider _clock;

    public AuthService(
        IUserIdentityService identityService,
        ITokenService tokenService,
        IPermissionService permissionService,
        ILogger<AuthService> logger,
        IRefreshTokenRepository refreshTokens,
        TimeProvider clock)
    {
        _identityService = identityService;
        _tokenService = tokenService;
        _permissionService = permissionService;
        _logger = logger;
        _refreshTokens = refreshTokens;
        _clock = clock;
    }

    public async Task<ApiResponse<RegisterResponse>> RegisterAsync(
        RegisterRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();

        string traceId = CreateTraceId();
        string email = NormalizeEmail(request.Email);

        if (!await _identityService.RoleExistsAsync(DefaultRole))
        {
            _logger.LogError(
                "Registration requires role {Role}. TraceId={TraceId}", DefaultRole, traceId);

            return ApiResponse<RegisterResponse>.CreateFailure(
                (int)HttpStatusCode.InternalServerError,
                "Registration is temporarily unavailable. Please try again later.",
                ErrorCodes.Authentication.ConfigurationError,
                traceId);
        }

        cancellationToken.ThrowIfCancellationRequested();
        if (await _identityService.FindByEmailAsync(email) is not null)
        {
            _logger.LogWarning("Registration rejected because the account exists. TraceId={TraceId}", traceId);

            return ApiResponse<RegisterResponse>.CreateFailure(
                (int)HttpStatusCode.Conflict,
                "An account already exists with the provided email address.",
                ErrorCodes.Authentication.AccountExists,
                traceId);
        }

        cancellationToken.ThrowIfCancellationRequested();
        var user = new User
        {
            FullName = request.FullName.Trim(),
            Email = email,
            UserName = email,
            PhoneNumber = request.PhoneNumber.Trim(),
            EmailConfirmed = false,
            PhoneNumberConfirmed = false
        };

        IdentityOperationResult createResult = await _identityService.CreateAsync(user, request.Password);
        if (!createResult.Succeeded)
        {
            _logger.LogWarning(
                "Identity rejected registration. ErrorCodes={ErrorCodes} TraceId={TraceId}",
                createResult.Errors.Select(error => error.Code).ToArray(), traceId);

            return ApiResponse<RegisterResponse>.CreateFailure(
                (int)HttpStatusCode.BadRequest,
                "Registration could not be completed. Please check the information provided.",
                ErrorCodes.Authentication.RegistrationFailed,
                traceId,
                createResult.Errors.Select(error => error.Description).ToArray());
        }

        // Complete or undo role assignment before observing request cancellation.
        IdentityOperationResult roleResult = await _identityService.AddToRoleAsync(user, DefaultRole);
        if (!roleResult.Succeeded)
        {
            _logger.LogError(
                "Role assignment failed. UserId={UserId} Role={Role} ErrorCodes={ErrorCodes} TraceId={TraceId}",
                user.Id, DefaultRole, roleResult.Errors.Select(error => error.Code).ToArray(), traceId);

            await RollbackRegistrationAsync(user, traceId);

            return ApiResponse<RegisterResponse>.CreateFailure(
                (int)HttpStatusCode.InternalServerError,
                "Your account could not be completed. Please try again later.",
                ErrorCodes.Authentication.RoleAssignmentFailed,
                traceId);
        }

        cancellationToken.ThrowIfCancellationRequested();
        IReadOnlyList<string> roles = NormalizeRoles(await _identityService.GetRolesAsync(user));
        IReadOnlyList<string> permissions = await _permissionService.GetEffectivePermissionsAsync(
            user, roles, cancellationToken);

        var response = new RegisterResponse
        {
            UserId = user.Id,
            FullName = user.FullName,
            Email = user.Email ?? string.Empty,
            PhoneNumber = user.PhoneNumber,
            EmailConfirmed = user.EmailConfirmed,
            PhoneNumberConfirmed = user.PhoneNumberConfirmed,
            Roles = roles,
            Permissions = permissions
        };

        _logger.LogInformation("Registration completed. UserId={UserId} TraceId={TraceId}", user.Id, traceId);

        return ApiResponse<RegisterResponse>.CreateSuccess(
            (int)HttpStatusCode.Created,
            "Registration successful. Your account has been created.",
            response,
            traceId);
    }

    public async Task<ApiResponse<LoginResponse>> LoginAsync(
        LoginRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();

        string traceId = CreateTraceId();
        User? user = await _identityService.FindByEmailAsync(NormalizeEmail(request.Email));
        if (user is null)
        {
            _logger.LogWarning("Login rejected because credentials were invalid. TraceId={TraceId}", traceId);
            return InvalidLoginResponse(traceId);
        }

        cancellationToken.ThrowIfCancellationRequested();
        if (await _identityService.IsLockedOutAsync(user))
        {
            return AccountLockedResponse(user, traceId);
        }

        // Identity enforces sign-in requirements and records failed password attempts.
        PasswordSignInResult signInResult = await _identityService.CheckPasswordSignInAsync(
            user, request.Password, lockoutOnFailure: true);

        if (signInResult.IsLockedOut)
        {
            return AccountLockedResponse(user, traceId);
        }

        if (!signInResult.Succeeded)
        {
            _logger.LogWarning("Login rejected. UserId={UserId} TraceId={TraceId}", user.Id, traceId);
            return InvalidLoginResponse(traceId);
        }

        cancellationToken.ThrowIfCancellationRequested();
        // Resolve roles once and reuse them for permissions and token claims.
        IReadOnlyList<string> roles = NormalizeRoles(await _identityService.GetRolesAsync(user));
        IReadOnlyList<string> permissions = await _permissionService.GetEffectivePermissionsAsync(
            user, roles, cancellationToken);

        cancellationToken.ThrowIfCancellationRequested();
        TokenResult token = _tokenService.CreateAccessToken(user, roles, permissions);
        RefreshTokenResult refresh = _tokenService.CreateRefreshToken();
        DateTime now = _clock.GetUtcNow().UtcDateTime;
        var stored = new RefreshToken
        {
            TokenHash = refresh.TokenHash, UserId = user.Id, FamilyId = Guid.NewGuid(),
            SecurityStamp = user.SecurityStamp ?? string.Empty,
            CreatedAtUtc = now, ExpiresAtUtc = refresh.ExpiresAtUtc
        };
        if (!await _refreshTokens.AddAsync(stored, now, cancellationToken))
            return InvalidLoginResponse(traceId);

        LoginResponse response = CreateTokenResponse(user, roles, permissions, token, refresh.Token, stored.ExpiresAtUtc);

        _logger.LogInformation("Login completed. UserId={UserId} TraceId={TraceId}", user.Id, traceId);

        return ApiResponse<LoginResponse>.CreateSuccess(
            (int)HttpStatusCode.OK, "Login successful.", response, traceId);
    }

    public async Task<ApiResponse<LoginResponse>> RefreshAsync(
        RefreshTokenRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        string traceId = CreateTraceId();
        if (!ValidRefreshToken(request.RefreshToken)) return InvalidRefreshResponse(traceId);

        RefreshToken? current = await _refreshTokens.FindByHashAsync(
            _tokenService.HashRefreshToken(request.RefreshToken), cancellationToken);
        if (current is null) return InvalidRefreshResponse(traceId);
        DateTime now = _clock.GetUtcNow().UtcDateTime;

        if (current.RevokedAtUtc.HasValue)
        {
            // Reusing a consumed credential compromises the entire login session.
            await _refreshTokens.RevokeFamilyAsync(current.UserId, current.FamilyId, now, cancellationToken);
            _logger.LogWarning("Refresh token reuse rejected. UserId={UserId} TraceId={TraceId}", current.UserId, traceId);
            return InvalidRefreshResponse(traceId);
        }
        if (current.ExpiresAtUtc <= now) return InvalidRefreshResponse(traceId);

        User? user = await _identityService.FindByIdAsync(current.UserId);
        if (user is null || user.SecurityStamp != current.SecurityStamp || await _identityService.IsLockedOutAsync(user))
        {
            await _refreshTokens.RevokeFamilyAsync(current.UserId, current.FamilyId, now, cancellationToken);
            return InvalidRefreshResponse(traceId);
        }

        IReadOnlyList<string> roles = NormalizeRoles(await _identityService.GetRolesAsync(user));
        IReadOnlyList<string> permissions = await _permissionService.GetEffectivePermissionsAsync(user, roles, cancellationToken);
        TokenResult access = _tokenService.CreateAccessToken(user, roles, permissions);
        RefreshTokenResult refresh = _tokenService.CreateRefreshToken();
        var replacement = new RefreshToken
        {
            TokenHash = refresh.TokenHash, UserId = user.Id, FamilyId = current.FamilyId,
            SecurityStamp = current.SecurityStamp, CreatedAtUtc = now,
            // Rotation cannot extend a session indefinitely; sign in again at this deadline.
            ExpiresAtUtc = current.ExpiresAtUtc
        };
        if (!await _refreshTokens.TryRotateAsync(current, replacement, now, cancellationToken))
        {
            await _refreshTokens.RevokeFamilyAsync(current.UserId, current.FamilyId, now, cancellationToken);
            return InvalidRefreshResponse(traceId);
        }

        return ApiResponse<LoginResponse>.CreateSuccess(200, "Tokens renewed.",
            CreateTokenResponse(user, roles, permissions, access, refresh.Token, replacement.ExpiresAtUtc), traceId);
    }

    public async Task<ApiResponse<object>> RevokeAsync(
        RefreshTokenRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        if (ValidRefreshToken(request.RefreshToken))
        {
            RefreshToken? current = await _refreshTokens.FindByHashAsync(
                _tokenService.HashRefreshToken(request.RefreshToken), cancellationToken);
            if (current is not null)
                await _refreshTokens.RevokeFamilyAsync(current.UserId, current.FamilyId,
                    _clock.GetUtcNow().UtcDateTime, cancellationToken);
        }
        // Possession of the refresh token authorizes revocation, even after access-token expiry.
        // Return the same result for unknown and already-revoked credentials.
        return ApiResponse<object>.CreateSuccess(200, "Session signed out.", null, CreateTraceId());
    }

    private static bool ValidRefreshToken(string? token) =>
        !string.IsNullOrWhiteSpace(token) && token.Length is >= 32 and <= 256;

    private static ApiResponse<LoginResponse> InvalidRefreshResponse(string traceId) =>
        ApiResponse<LoginResponse>.CreateFailure(401, "The refresh token is invalid or expired. Please sign in again.",
            ErrorCodes.Authentication.InvalidRefreshToken, traceId);

    private static LoginResponse CreateTokenResponse(User user, IReadOnlyList<string> roles,
        IReadOnlyList<string> permissions, TokenResult access, string refreshToken, DateTime refreshExpiresAtUtc) => new()
    {
        UserId = user.Id, FullName = user.FullName, Email = user.Email ?? string.Empty,
        PhoneNumber = user.PhoneNumber, EmailConfirmed = user.EmailConfirmed,
        PhoneNumberConfirmed = user.PhoneNumberConfirmed,
        AccessToken = access.AccessToken, AccessTokenExpiresAtUtc = access.ExpiresAtUtc,
        RefreshToken = refreshToken, RefreshTokenExpiresAtUtc = refreshExpiresAtUtc,
        Roles = roles, Permissions = permissions
    };

    private async Task RollbackRegistrationAsync(User user, string traceId)
    {
        IdentityOperationResult result = await _identityService.DeleteAsync(user);
        if (result.Succeeded)
        {
            _logger.LogInformation("Registration rollback completed. UserId={UserId} TraceId={TraceId}", user.Id, traceId);
            return;
        }

        _logger.LogCritical(
            "Registration rollback failed. UserId={UserId} ErrorCodes={ErrorCodes} TraceId={TraceId}",
            user.Id, result.Errors.Select(error => error.Code).ToArray(), traceId);
    }

    private ApiResponse<LoginResponse> AccountLockedResponse(User user, string traceId)
    {
        _logger.LogWarning("Login rejected for locked account. UserId={UserId} TraceId={TraceId}", user.Id, traceId);

        return ApiResponse<LoginResponse>.CreateFailure(
            (int)HttpStatusCode.Locked,
            "Your account has been temporarily locked after multiple failed sign-in attempts. Please try again later.",
            ErrorCodes.Authentication.AccountLocked,
            traceId);
    }

    private static ApiResponse<LoginResponse> InvalidLoginResponse(string traceId) =>
        ApiResponse<LoginResponse>.CreateFailure(
            (int)HttpStatusCode.Unauthorized,
            "The email or password you entered is incorrect.",
            ErrorCodes.Authentication.InvalidCredentials,
            traceId);

    private static IReadOnlyList<string> NormalizeRoles(IEnumerable<string> roles) => roles
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .OrderBy(role => role, StringComparer.OrdinalIgnoreCase)
        .ToArray();

    private static string NormalizeEmail(string email) => email.Trim().ToLowerInvariant();

    private static string CreateTraceId() => Activity.Current?.Id ?? Guid.NewGuid().ToString();
}
