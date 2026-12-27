using Rewardly.Domain.Enums;

namespace Rewardly.Infra.Persistence.Documents;

public sealed class IdempotencyDocument
{
    public string IdempotencyKey { get; private set; }
    public string CommandType { get; private set; }
    public string RequestHash { get; private set; }
    public IdempotencyStatus Status { get; private set; }
    public string? Response { get; private set; }
    public DateTime CreatedAt { get; private set; }
    public DateTime? CompletedAt { get; private set; }

    public IdempotencyDocument(
        string idempotencyKey,
        string commandType,
        string requestHash,
        IdempotencyStatus status,
        string? response,
        DateTime createdAt,
        DateTime? completedAt)
    {
        IdempotencyKey = idempotencyKey;
        CommandType = commandType;
        RequestHash = requestHash;
        Status = status;
        Response = response;
        CreatedAt = createdAt;
        CompletedAt = completedAt;
    }
}
