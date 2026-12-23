using Rewardly.Domain.Enums;

namespace Rewardly.Domain.Entities;

public sealed class IdempotencyRecord
{
    public string IdempotencyKey { get; }
    public string CommandType { get; }
    public string RequestHash { get; }
    public IdempotencyStatus Status { get; private set; }
    public string? Response { get; private set; }
    public DateTime CreatedAt {  get; }
    public DateTime? CompletedAt { get; private set; }

    public IdempotencyRecord(string idempotencyKey, string commandType, string requestHash)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(idempotencyKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(commandType);
        ArgumentException.ThrowIfNullOrWhiteSpace(requestHash);

        IdempotencyKey = idempotencyKey;
        CommandType = commandType;
        RequestHash = requestHash;
        Status = IdempotencyStatus.Processing;
        CreatedAt = DateTime.UtcNow;
    }

    public void Complete(string response)
    {
        ArgumentNullException.ThrowIfNull(response);

        if (Status != IdempotencyStatus.Processing)
            throw new InvalidOperationException("Only processing records can be completed.");

        Response = response;
        Status = IdempotencyStatus.Completed;
        CompletedAt = DateTime.UtcNow;
    }
}
