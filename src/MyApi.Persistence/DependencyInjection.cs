using MyApi.Persistence.Repositories;
using MyApi.Persistence.Logging;

namespace MyApi.Persistence;

public static class DependencyInjection
{
    public static IServiceCollection AddPersistence(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddDbContext<ApplicationDbContext>(options =>
            options.UseSqlServer(configuration.GetConnectionString("DefaultConnection")
                ?? throw new InvalidOperationException("DefaultConnection was not configured.")));
        services.AddIdentityConfiguration();
        services.AddScoped<UserIdentityService>();
        services.AddScoped<IUserIdentityService, LoggedUserIdentityService>();
        services.AddScoped<UserAuthorizationRepository>();
        services.AddScoped<IUserAuthorizationRepository, LoggedUserAuthorizationRepository>();
        services.AddScoped<RefreshTokenRepository>();
        services.AddScoped<IRefreshTokenRepository, LoggedRefreshTokenRepository>();
        return services;
    }

    private static IServiceCollection AddIdentityConfiguration(
        this IServiceCollection services)
    {
        services.AddDataProtection();

        services
            .AddIdentityCore<ApplicationUser>(
                options =>
                {
                    options.User.RequireUniqueEmail =
                        true;

                    // Contact verification is optional until a confirmation workflow is available.
                    options.SignIn.RequireConfirmedEmail =
                        false;

                    options.SignIn.RequireConfirmedPhoneNumber =
                        false;

                    // Password requirements.
                    options.Password.RequiredLength =
                        8;

                    options.Password.RequireDigit =
                        true;

                    options.Password.RequireLowercase =
                        true;

                    options.Password.RequireUppercase =
                        true;

                    options.Password.RequireNonAlphanumeric =
                        true;

                    // Lock account after repeated failed attempts.
                    options.Lockout.AllowedForNewUsers =
                        true;

                    options.Lockout.MaxFailedAccessAttempts =
                        5;

                    options.Lockout.DefaultLockoutTimeSpan =
                        TimeSpan.FromMinutes(10);
                })
            .AddRoles<IdentityRole>()
            .AddEntityFrameworkStores<ApplicationDbContext>()
            .AddSignInManager()
            .AddDefaultTokenProviders();

        return services;
    }
}
