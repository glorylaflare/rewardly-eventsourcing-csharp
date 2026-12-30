using FluentValidation;
using FluentValidation.Results;

namespace Rewardly.Application.Pipeline.Behaviors;

public sealed class ValidationBehavior<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse>
    where TRequest : IRequest<TResponse>
{
    private readonly IEnumerable<IValidator<TRequest>> _validators;

    public ValidationBehavior(IEnumerable<IValidator<TRequest>> validators)
    {
        _validators = validators;
    }

    public async Task<TResponse> HandleAsync(TRequest request, RequestHandlerDelegate<TResponse> next, CancellationToken cancellationToken)
    {
        IValidator<TRequest>[] validators = _validators.ToArray();

        if (validators.Length == 0)
            return await next();

        List<ValidationFailure> failures = [];

        foreach (IValidator<TRequest> validator in validators)
        {
            ValidationContext<TRequest> context = new(request);

            ValidationResult result = await validator.ValidateAsync(
                context,
                cancellationToken);

            failures.AddRange(result.Errors);
        }

        if (failures.Count > 0)
            throw new ValidationException(failures);

        return await next();
    }
}
