namespace Rewardly.Domain.Exceptions;

public class IdempotencyInProgressException : RewardlyException
{
    public IdempotencyInProgressException(string message, string errorCode) : base(
        message,
        errorCode,
        RewardlyExceptionCategory.Application) { }
}
