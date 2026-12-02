namespace MyApi.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<JwtSettings>().Bind(configuration.GetSection(JwtSettings.SectionName))
            .Validate(settings => !string.IsNullOrWhiteSpace(settings.Key) && settings.Key.Length >= 32,
                "JWT signing key must contain at least 32 characters.")
            .Validate(settings => !string.IsNullOrWhiteSpace(settings.Issuer), "JWT issuer is required.")
            .Validate(settings => !string.IsNullOrWhiteSpace(settings.Audience), "JWT audience is required.")
            .ValidateOnStart();
        services.AddScoped<ITokenService, TokenService>();
        return services;
    }
}
