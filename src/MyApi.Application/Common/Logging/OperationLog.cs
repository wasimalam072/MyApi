namespace MyApi.Application.Common.Logging;

/// <summary>
/// Logs an operation's lifetime without inspecting arguments or return values.
/// Always complete or mark failure/cancellation, then dispose in a finally block.
/// </summary>
public sealed class OperationLog : IDisposable
{
    private static readonly AsyncLocal<OperationContext?> Current = new();
    private readonly OperationContext? _parent;
    private readonly OperationContext _context;
    private readonly ILogger _logger;
    private readonly IDisposable? _scope;
    private readonly LogLevel _level;
    private readonly long _startedAt = Stopwatch.GetTimestamp();
    private string _outcome = "Incomplete";
    private int? _statusCode;
    private bool _disposed;

    public string CorrelationId => _context.CorrelationId;

    private OperationLog(ILogger logger, string operation, LogLevel level, string? correlationId)
    {
        _logger = logger;
        _level = level;
        _parent = Current.Value;
        _context = new OperationContext(Guid.NewGuid().ToString("N"),
            correlationId ?? _parent?.CorrelationId ?? Activity.Current?.TraceId.ToString() ?? Guid.NewGuid().ToString("N"));
        Current.Value = _context;
        _scope = logger.BeginScope(new Dictionary<string, object?>
        {
            ["Operation"] = operation,
            ["OperationId"] = _context.Id,
            ["ParentOperationId"] = _parent?.Id,
            ["CorrelationId"] = _context.CorrelationId
        });
        logger.Log(level, new EventId(5100, "OperationStarted"), "Operation started: {Operation}", operation);
    }

    public static OperationLog Start(ILogger logger, string operation, LogLevel level = LogLevel.Information,
        string? correlationId = null) => new(logger, operation, level, correlationId);

    public void Complete(int? statusCode = null)
    {
        _statusCode = statusCode;
        _outcome = statusCode >= 500 ? "Failed" : statusCode >= 400 ? "Rejected" : "Completed";
    }

    public void Cancel()
    {
        _outcome = "Cancelled";
        _logger.Log(_level, new EventId(5102, "OperationCancelled"), "Operation cancelled by its caller.");
    }

    public void Fail(Exception exception, bool includeException = false)
    {
        _outcome = "Faulted";
        // Inner operations record the type; the API exception handler or outer
        // client boundary records the full exception once, without duplicate stacks.
        _logger.Log(LogLevel.Error, new EventId(5103, "OperationFaulted"),
            includeException ? exception : null, "Operation threw {ExceptionType}.", exception.GetType().FullName);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try
        {
            LogLevel level = _outcome is "Faulted" or "Failed" ? LogLevel.Error
                : _outcome is "Rejected" or "Incomplete" ? LogLevel.Warning : _level;
            _logger.Log(level, new EventId(5101, "OperationFinished"),
                "Operation finished. Outcome={Outcome} ElapsedMs={ElapsedMs} StatusCode={StatusCode}",
                _outcome, Stopwatch.GetElapsedTime(_startedAt).TotalMilliseconds, _statusCode);
        }
        finally
        {
            _scope?.Dispose();
            Current.Value = _parent;
        }
    }

    public static async Task<T> RunAsync<T>(ILogger logger, string operation, Func<Task<T>> action,
        CancellationToken cancellationToken = default, LogLevel level = LogLevel.Information,
        Func<T, int?>? statusCode = null, bool includeException = false)
    {
        var log = Start(logger, operation, level);
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            T result = await action();
            log.Complete(statusCode?.Invoke(result));
            return result;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            log.Cancel();
            throw;
        }
        catch (HttpRequestException exception) when (exception.StatusCode is >= HttpStatusCode.BadRequest and < HttpStatusCode.InternalServerError)
        {
            log.Complete((int)exception.StatusCode.Value);
            throw;
        }
        catch (Exception exception)
        {
            log.Fail(exception, includeException);
            throw;
        }
        finally { log.Dispose(); }
    }

    public static async Task RunAsync(ILogger logger, string operation, Func<Task> action,
        CancellationToken cancellationToken = default, LogLevel level = LogLevel.Information, bool includeException = false) =>
        await RunAsync(logger, operation, async () => { await action(); return true; },
            cancellationToken, level, includeException: includeException);

    public static Task<ApiResponse<T>> RunApiAsync<T>(ILogger logger, string operation, Func<Task<ApiResponse<T>>> action,
        CancellationToken cancellationToken = default, LogLevel level = LogLevel.Information, bool includeException = false) =>
        RunAsync(logger, operation, action, cancellationToken, level, result => result.StatusCode, includeException);

    public static T Run<T>(ILogger logger, string operation, Func<T> action,
        LogLevel level = LogLevel.Debug, Func<T, int?>? statusCode = null)
    {
        var log = Start(logger, operation, level);
        try
        {
            T result = action();
            log.Complete(statusCode?.Invoke(result));
            return result;
        }
        catch (Exception exception)
        {
            log.Fail(exception);
            throw;
        }
        finally { log.Dispose(); }
    }

    private sealed record OperationContext(string Id, string CorrelationId);
}
