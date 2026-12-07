using MyApi.Application.Common.Logging;

namespace MyApi.Presentation.Middleware;

/// <summary>Tracks the entire request, including handled exceptions and middleware rejections.</summary>
public sealed class RequestLoggingMiddleware(RequestDelegate next, ILogger<RequestLoggingMiddleware> logger)
{
    public async Task InvokeAsync(HttpContext context)
    {
        using var scope = logger.BeginScope(new Dictionary<string, object?>
        {
            ["HttpMethod"] = context.Request.Method,
            ["TraceId"] = Activity.Current?.Id ?? context.TraceIdentifier
        });
        // Use a server-generated identifier, not an untrusted incoming header.
        var operation = OperationLog.Start(logger, "HttpRequest", correlationId: Guid.NewGuid().ToString("N"));
        context.Response.OnStarting(() =>
        {
            context.Response.Headers["X-Correlation-ID"] = operation.CorrelationId;
            return Task.CompletedTask;
        });
        try
        {
            await next(context);
            if (context.RequestAborted.IsCancellationRequested) operation.Cancel();
            else operation.Complete(context.Response.StatusCode);
        }
        catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested)
        {
            operation.Cancel();
            throw;
        }
        catch (Exception exception)
        {
            // Unhandled failures are reported by the exception handler/server.
            operation.Fail(exception);
            throw;
        }
        finally
        {
            // Route templates exclude user IDs, query strings, and other input.
            logger.LogDebug("Request route: {Route}", (context.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText);
            operation.Dispose();
        }
    }
}
