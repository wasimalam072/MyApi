using Microsoft.Extensions.DependencyInjection.Extensions;

namespace MyApi.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        // Bind once at the composition boundary. Consumers receive validated IOptions<JwtSettings>.
        services.AddOptions<JwtSettings>().Bind(configuration.GetSection(JwtSettings.SectionName))
            .Validate(settings => !string.IsNullOrWhiteSpace(settings.Key) && settings.Key.Length >= 32,
                "JWT signing key must contain at least 32 characters.")
            .Validate(settings => !string.IsNullOrWhiteSpace(settings.Issuer), "JWT issuer is required.")
            .Validate(settings => !string.IsNullOrWhiteSpace(settings.Audience), "JWT audience is required.")
            .Validate(settings => settings.ExpirationMinutes is > 0 and <= 60,
                "JWT expiration must be between 1 and 60 minutes.")
            .Validate(settings => settings.RefreshTokenExpirationDays is > 0 and <= 90,
                "Refresh-token expiration must be between 1 and 90 days.")
            .ValidateOnStart();
        services.TryAddSingleton(TimeProvider.System);
        services.AddScoped<TokenService>();
        services.AddScoped<ITokenService, LoggedTokenService>();
        return services;
    }
}
