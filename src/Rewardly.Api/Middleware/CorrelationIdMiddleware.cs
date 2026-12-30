using Rewardly.Application.Logging;

namespace Rewardly.Api.Middleware;

public sealed class CorrelationIdMiddleware
{
    public const string HeaderName = "X-Correlation-ID";
    public const string ItemKey = "CorrelationId";

    private readonly RequestDelegate _next;
    private readonly ILogger<CorrelationIdMiddleware> _logger;

    public CorrelationIdMiddleware(RequestDelegate next, ILogger<CorrelationIdMiddleware> logger)
    {
        _next = next;
        _logger = logger;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        string? incoming = context.Request.Headers[HeaderName].FirstOrDefault();
        string correlationId = string.IsNullOrWhiteSpace(incoming) || incoming.Length > 64
            ? context.TraceIdentifier
            : incoming;

        context.Items[ItemKey] = correlationId;
        context.Response.Headers[HeaderName] = correlationId;

        using (_logger.BeginCorrelationScope(correlationId))
        {
            await _next(context);
        }
    }
}
