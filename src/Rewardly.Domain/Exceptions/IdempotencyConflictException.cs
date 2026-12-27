namespace Rewardly.Domain.Exceptions;

public class IdempotencyConflictException : RewardlyException
{
    public IdempotencyConflictException(string message, string errorCode) : base(
        message, 
        errorCode, 
        RewardlyExceptionCategory.Application) { }
}
