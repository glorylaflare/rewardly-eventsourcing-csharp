using Microsoft.Extensions.Logging;
using Rewardly.Application.Interfaces.Bus.Command;
using Rewardly.Domain.Exceptions;

namespace Rewardly.Application.Pipeline.Behaviors;

public sealed class ExceptionBehavior<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse>
    where TRequest : ICommand<TResponse>
{
    private readonly ILogger<ExceptionBehavior<TRequest, TResponse>> _logger;

    public ExceptionBehavior(ILogger<ExceptionBehavior<TRequest, TResponse>> logger)
    {
        _logger = logger;
    }

    public async Task<TResponse> HandleAsync(TRequest request, RequestHandlerDelegate<TResponse> next, CancellationToken cancellationToken)
    {
        try
        {
            return await next();
        }
        // Falhas esperadas (negócio/validação) já são registradas pelo GlobalExceptionHandler.
        catch (Exception ex) when (ex is not RewardlyException and not FluentValidation.ValidationException)
        {
            _logger.LogError(ex, "Error executing command {Command}", typeof(TRequest).Name);

            throw;
        }
    }
}
