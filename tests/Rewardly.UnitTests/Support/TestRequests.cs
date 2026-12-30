using Microsoft.Extensions.Logging;
using Rewardly.Application.Interfaces.Bus.Command;
using Rewardly.Application.Interfaces.Bus.Query;

namespace Rewardly.UnitTests.Support;

public sealed record TestCommand(string IdempotencyKey, int Value) : IIdempotencyCommand<string>;

public sealed record PlainCommand(int Value) : ICommand<string>;

public sealed record TestQuery(int Value) : IQuery<string>;

public sealed class ListLogger<T> : ILogger<T>
{
    public List<(LogLevel Level, string Message, Exception? Exception)> Entries { get; } = new();

    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        => Entries.Add((logLevel, formatter(state, exception), exception));
}
