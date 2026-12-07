using MyApi.Application.Common.Logging;

namespace MyApi.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        services.AddScoped<AuthService>();
        services.AddScoped<IAuthService, LoggedAuthService>();
        services.AddScoped<UserService>();
        services.AddScoped<IUserService, LoggedUserService>();
        services.AddScoped<AdminUsersService>();
        services.AddScoped<IAdminUsersService, LoggedAdminUsersService>();
        services.AddScoped<UserResponseMapper>();
        services.AddScoped<IUserResponseMapper, LoggedUserResponseMapper>();
        services.AddScoped<PermissionService>();
        services.AddScoped<IPermissionService, LoggedPermissionService>();
        services.AddScoped<UserPermissionService>();
        services.AddScoped<IUserPermissionService, LoggedUserPermissionService>();
        services.AddScoped<UserRoleService>();
        services.AddScoped<IUserRoleService, LoggedUserRoleService>();
        return services;
    }
}
