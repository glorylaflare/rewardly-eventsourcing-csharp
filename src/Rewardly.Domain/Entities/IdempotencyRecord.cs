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

    private IdempotencyRecord(
        string idempotencyKey,
        string commandType,
        string requestHash,
        IdempotencyStatus status,
        string? response,
        DateTime createdAt,
        DateTime? completedAt)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(idempotencyKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(commandType);
        ArgumentException.ThrowIfNullOrWhiteSpace(requestHash);

        if (status == IdempotencyStatus.Completed &&
            (response is null || completedAt is null))
        {
            throw new ArgumentException("Completed records must contain a response and completion timestamp.");
        }

        if (status == IdempotencyStatus.Processing &&
            (response is not null || completedAt is not null))
        {
            throw new ArgumentException("Processing records cannot contain a response or completion timestamp.");
        }

        IdempotencyKey = idempotencyKey;
        CommandType = commandType;
        RequestHash = requestHash;
        Status = status;
        Response = response;
        CreatedAt = createdAt;
        CompletedAt = completedAt;
    }

    public static IdempotencyRecord Restore(
        string idempotencyKey,
        string commandType,
        string requestHash,
        IdempotencyStatus status,
        string? response,
        DateTime createdAt,
        DateTime? completedAt)
        => new IdempotencyRecord(idempotencyKey, commandType, requestHash, status, response, createdAt, completedAt);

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
