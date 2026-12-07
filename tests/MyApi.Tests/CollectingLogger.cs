using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;

namespace MyApi.Tests;

internal sealed class CollectingLogger<T> : ILogger<T>
{
    private readonly LoggerExternalScopeProvider _scopes = new();
    public ConcurrentQueue<Entry> Entries { get; } = new();

    public IDisposable BeginScope<TState>(TState state) where TState : notnull => _scopes.Push(state);
    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(LogLevel level, EventId eventId, TState state, Exception? exception,
        Func<TState, Exception?, string> formatter)
    {
        var properties = new Dictionary<string, object?>();
        _scopes.ForEachScope((scope, values) =>
        {
            if (scope is IEnumerable<KeyValuePair<string, object?>> pairs)
                foreach (var pair in pairs) values[pair.Key] = pair.Value;
        }, properties);
        if (state is IEnumerable<KeyValuePair<string, object?>> fields)
            foreach (var pair in fields) properties[pair.Key] = pair.Value;
        Entries.Enqueue(new Entry(level, eventId.Name, formatter(state, exception), properties, exception));
    }

    internal sealed record Entry(LogLevel Level, string? Event, string Message,
        IReadOnlyDictionary<string, object?> Properties, Exception? Exception);
}
