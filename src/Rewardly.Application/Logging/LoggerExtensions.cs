using Microsoft.Extensions.Logging;

namespace Rewardly.Application.Logging;

public static class LoggerExtensions
{
    private const int CORRELATION_ID_SHORT_LENGTH = 8;

    public static IDisposable BeginCorrelationScope(this ILogger logger, string? correlationId = null)
    {
        string safeCorrelationId = string.IsNullOrWhiteSpace(correlationId)
            ? Guid.NewGuid().ToString("N")
            : correlationId;

        var scopeContext = new Dictionary<string, object>
        {
            ["CorrelationId"] = safeCorrelationId,
            ["CorrelationIdShort"] = BuildShortCorrelationId(safeCorrelationId),
        };

        return logger.BeginScope(scopeContext)!;
    }

    private static string BuildShortCorrelationId(string correlationId)
    {
        return correlationId.Length <= CORRELATION_ID_SHORT_LENGTH
            ? correlationId.ToUpperInvariant()
            : correlationId[^CORRELATION_ID_SHORT_LENGTH..].ToUpperInvariant();
    }
}
