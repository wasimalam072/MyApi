namespace MyApi.Presentation.Authentication;

/// <summary>
/// Configures bearer authentication from the same validated options used to sign tokens.
/// Security settings remain consistent for the host lifetime; changes require a restart.
/// </summary>
internal sealed class ConfigureJwtBearerOptions(IOptions<JwtSettings> jwtOptions)
    : IConfigureNamedOptions<JwtBearerOptions>
{
    public void Configure(JwtBearerOptions options) => Configure(Options.DefaultName, options);

    public void Configure(string? name, JwtBearerOptions options)
    {
        if (name != JwtBearerDefaults.AuthenticationScheme) return;

        JwtSettings settings = jwtOptions.Value;
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = settings.Issuer,
            ValidateAudience = true,
            ValidAudience = settings.Audience,
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(settings.Key)),
            ValidateLifetime = true,
            RequireExpirationTime = true,
            RequireSignedTokens = true,
            ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
            ClockSkew = TimeSpan.Zero,
            NameClaimType = ClaimTypes.NameIdentifier,
            RoleClaimType = ClaimTypes.Role
        };

        options.Events = new JwtBearerEvents
        {
            OnTokenValidated = context => context.HttpContext.RequestServices
                .GetRequiredService<CurrentUserAuthorization>().RefreshAsync(context),
            OnChallenge = async context =>
            {
                context.HandleResponse();
                context.Response.Headers.WWWAuthenticate = context.AuthenticateFailure is null
                    ? "Bearer" : "Bearer error=\"invalid_token\"";

                string traceId = Activity.Current?.Id ?? context.HttpContext.TraceIdentifier;
                ApiResponse<object> response = ApiResponse<object>.CreateFailure(
                    StatusCodes.Status401Unauthorized,
                    "Your authentication session is invalid or has expired. Please sign in again.",
                    ErrorCodes.Authentication.Unauthorized, traceId);

                context.Response.StatusCode = response.StatusCode;
                context.Response.ContentType = "application/json";
                await context.Response.WriteAsJsonAsync(response);
            }
        };
    }
}
