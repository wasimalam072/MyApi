// Available even if configuration or dependency-injection construction fails.
await using var startupLogger = new LoggerConfiguration().WriteTo.Console().CreateLogger();
WebApplication? app = null;

try
{
    var builder = WebApplication.CreateBuilder(args);
    builder.Host.UseSerilog((context, services, configuration) => configuration
        .ReadFrom.Configuration(context.Configuration)
        .ReadFrom.Services(services)
        .Enrich.FromLogContext(), preserveStaticLogger: true);

    builder.Services
        .AddApplication()
        .AddInfrastructure(builder.Configuration)
        .AddPersistence(builder.Configuration)
        .AddPresentation(builder.Configuration);

    app = builder.Build();
    app.UseApiPipeline();
    app.Logger.LogInformation("Starting MyApi in {Environment}", app.Environment.EnvironmentName);

    if (app.Environment.IsDevelopment())
    {
        await IdentitySeeder.SeedAsync(
            app.Services,
            app.Configuration);
    }

    // Dispose in finally so failures can still be logged before sinks are flushed.
    await app.StartAsync();
    await app.WaitForShutdownAsync();
}
catch (Exception exception) when (exception is not HostAbortedException)
{
    if (app is null) startupLogger.Fatal(exception, "MyApi failed before host initialization.");
    else app.Logger.LogCritical(exception, "MyApi terminated unexpectedly.");
    throw;
}
finally
{
    // Each host owns its logger; parallel test hosts cannot replace/close each other's sinks.
    if (app is not null) await app.DisposeAsync();
}

// Lets integration tests host the real application.
public partial class Program { }
