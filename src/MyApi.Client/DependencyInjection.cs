using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Logging;

namespace MyApi.Client;

public static class DependencyInjection
{
    public static IServiceCollection AddMyApiClient(this IServiceCollection services, Action<MyApiClientOptions> configure)
    {
        services.AddOptions<MyApiClientOptions>().Configure(configure);
        services.TryAddSingleton(TimeProvider.System);
        services.AddHttpClient("MyApi.Transport")
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
            {
                AllowAutoRedirect = false, UseCookies = false, PooledConnectionLifetime = TimeSpan.FromMinutes(2)
            });
        // Session state lives in the consuming scope, never in a pooled factory handler.
        services.AddScoped(provider =>
        {
            var factory = provider.GetRequiredService<IHttpClientFactory>();
            var handlers = provider.GetRequiredService<IHttpMessageHandlerFactory>();
            return new MyApiClient(handlers.CreateHandler("MyApi.Transport"), factory.CreateClient("MyApi.Transport"),
                provider.GetRequiredService<IOptions<MyApiClientOptions>>().Value,
                provider.GetRequiredService<TimeProvider>(), provider.GetRequiredService<ILogger<MyApiClient>>());
        });
        return services;
    }
}
