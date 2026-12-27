namespace Rewardly.Domain.Errors;

public static class IdempotencyErrorCodes
{
    public const string IdempotencyConflict = "IDEMPOTENCY_CONFLICT";
    public const string IdempotencyAlreadyBeingProcessed = "IDEMPOTENCY_ALREADY_BEING_PROCESSED";
}
