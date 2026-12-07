namespace MyApi.Presentation.Extensions;

/// <summary>
/// Contains configuration for the HTTP request pipeline.
/// </summary>
public static class ApplicationBuilderExtensions
{
    /// <summary>
    /// Configures middleware used by the Web API.
    ///
    /// Middleware order is important:
    /// request logging wraps exception handling, followed by transport/security,
    /// rate limiting, API-key protection, authentication, and authorization.
    /// </summary>
    public static WebApplication UseApiPipeline(
        this WebApplication app)
    {
        // Keep correlation scopes active through exception handling and response writing.
        app.UseMiddleware<RequestLoggingMiddleware>();
        app.UseExceptionHandler();

        if (!app.Environment.IsDevelopment())
        {
            // Adds HTTP Strict Transport Security headers
            // when running outside development.
            app.UseHsts();
        }

        ConfigureSwagger(app);

        app.UseHttpsRedirection();

        // Resolve endpoint policies, then reject excess requests before API-key
        // checks, JWT validation, Identity queries, and controller work.
        app.UseRouting();
        app.UseRateLimiter();

        // API-key validation happens before JWT authentication.
        // This protects even anonymous API endpoints such as login.
        app.UseMiddleware<ApiKeyMiddleware>();

        app.UseAuthentication();

        app.UseAuthorization();

        app.MapControllers();

        ConfigureRootEndpoint(app);

        return app;
    }

    private static void ConfigureSwagger(
        WebApplication app)
    {
        app.UseSwagger();

        app.UseSwaggerUI(
            options =>
            {
                IApiVersionDescriptionProvider provider =
                    app.Services
                        .GetRequiredService<
                            IApiVersionDescriptionProvider>();

                foreach (
                    ApiVersionDescription description
                    in provider.ApiVersionDescriptions)
                {
                    options.SwaggerEndpoint(
                        $"/swagger/{description.GroupName}/swagger.json",
                        description.GroupName
                            .ToUpperInvariant());
                }
            });
    }

    private static void ConfigureRootEndpoint(
        WebApplication app)
    {
        if (app.Environment.IsDevelopment())
        {
            app.MapGet(
                "/",
                () => Results.Redirect(
                    "/swagger"));

            return;
        }

        app.MapGet(
            "/",
            () => Results.Ok(
                new
                {
                    application = "MyApi",
                    status = "Running"
                }));
    }
}
