using Microsoft.AspNetCore.Diagnostics;
using Rewardly.Api.Mapper;
using Rewardly.Api.Middleware;
using System.Text.Json;

namespace Rewardly.Api.Handlers;

public sealed class GlobalExceptionHandler : IExceptionHandler
{
    private readonly IExceptionMapper _exceptionMapper;
    private readonly ILogger<GlobalExceptionHandler> _logger;

    public GlobalExceptionHandler(
        IExceptionMapper exceptionMapper,
        ILogger<GlobalExceptionHandler> logger)
    {
        _exceptionMapper = exceptionMapper;
        _logger = logger;
    }

    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        ExceptionMapping mapping = _exceptionMapper.Map(exception);

        if (mapping.StatusCode >= System.Net.HttpStatusCode.InternalServerError)
        {
            _logger.LogError(exception, "Unhandled exception. ErrorCode: {ErrorCode}", mapping.ErrorCode);
        }
        else
        {
            _logger.LogWarning("Request failed. ErrorCode: {ErrorCode}", mapping.ErrorCode);
        }

        var problemDetails = new ProblemDetails
        {
            Type = $"/errors/{mapping.ErrorCode.ToLowerInvariant()}",
            Status = (int)mapping.StatusCode,
            Title = "An error occurred while processing the request.",
            Detail = mapping.Message,
            Instance = httpContext.Request.Path
        };

        problemDetails.Extensions["errorCode"] = mapping.ErrorCode;
        problemDetails.Extensions["correlationId"] = httpContext.Items[CorrelationIdMiddleware.ItemKey] ?? httpContext.TraceIdentifier;
        problemDetails.Extensions["traceId"] = System.Diagnostics.Activity.Current?.Id ?? httpContext.TraceIdentifier;

        httpContext.Response.StatusCode = (int)mapping.StatusCode;

        await httpContext.Response.WriteAsJsonAsync(problemDetails, (JsonSerializerOptions?)null, "application/problem+json", cancellationToken);

        return true;
    }
}
