using System.Globalization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;

namespace MyApi.Presentation.RateLimiting;

public static class RateLimitingExtensions
{
    public static IServiceCollection AddApiRateLimiting(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddSingleton<IValidateOptions<RateLimitSettings>, RateLimitSettingsValidator>();
        services.AddOptions<RateLimitSettings>()
            .Bind(configuration.GetSection(RateLimitSettings.SectionName))
            .ValidateOnStart();
        services.AddRateLimiter(_ => { });
        services.AddOptions<RateLimiterOptions>().Configure<IOptions<RateLimitSettings>>((options, configured) =>
        {
            RateLimitSettings settings = configured.Value;
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.OnRejected = WriteRejectionAsync;
            options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
                !context.Request.Path.StartsWithSegments("/api")
                    ? RateLimitPartition.GetNoLimiter("non-api")
                    : Partition(context, settings.Enabled, settings.Api));
            options.AddPolicy(RateLimitPolicies.Authentication,
                context => Partition(context, settings.Enabled, settings.Authentication));
            options.AddPolicy(RateLimitPolicies.TokenRenewal,
                context => Partition(context, settings.Enabled, settings.TokenRenewal));
        });
        return services;
    }

    private static RateLimitPartition<string> Partition(HttpContext context, bool enabled, TokenBucketSettings settings)
    {
        if (!enabled) return RateLimitPartition.GetNoLimiter("disabled");

        // Use the connection address, never raw forwarding headers, an API key, or
        // unvalidated JWT claims. Normalize IPv4-mapped IPv6 to the same partition.
        var address = context.Connection.RemoteIpAddress;
        if (address?.IsIPv4MappedToIPv6 == true) address = address.MapToIPv4();
        string client = address?.ToString() ?? "unknown";
        return RateLimitPartition.GetTokenBucketLimiter(client, _ => new TokenBucketRateLimiterOptions
        {
            TokenLimit = settings.TokenLimit,
            TokensPerPeriod = settings.TokensPerPeriod,
            ReplenishmentPeriod = TimeSpan.FromSeconds(settings.ReplenishmentPeriodSeconds),
            AutoReplenishment = true,
            QueueLimit = 0,
            QueueProcessingOrder = QueueProcessingOrder.OldestFirst
        });
    }

    private static async ValueTask WriteRejectionAsync(OnRejectedContext rejected, CancellationToken cancellationToken)
    {
        HttpContext context = rejected.HttpContext;
        context.Response.StatusCode = StatusCodes.Status429TooManyRequests;
        context.Response.Headers.CacheControl = "no-store";
        if (rejected.Lease.TryGetMetadata(MetadataName.RetryAfter, out TimeSpan retryAfter))
            context.Response.Headers.RetryAfter = Math.Max(1, (long)Math.Ceiling(retryAfter.TotalSeconds))
                .ToString(CultureInfo.InvariantCulture);

        var response = ApiResponse<object>.CreateFailure(StatusCodes.Status429TooManyRequests,
            "Too many requests. Please try again later.", ErrorCodes.General.RateLimitExceeded,
            Activity.Current?.Id ?? context.TraceIdentifier);
        await context.Response.WriteAsJsonAsync(response, cancellationToken);
    }
}
