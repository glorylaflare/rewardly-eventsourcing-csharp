namespace Rewardly.Infra.Persistence.Documents;

public sealed class SnapshotDocument
{
    public Guid AggregateId { get; private set; }
    public string AggregateType { get; private set; }
    public int Version { get; private set; }
    public string State { get; private set; }
    public DateTime CreatedAt { get; private set; }

    public SnapshotDocument(
        Guid aggregateId, 
        string? aggregateType, 
        int version, 
        string? state, 
        DateTime createdAt)
    {
        AggregateId = aggregateId;
        AggregateType = aggregateType ?? null!;
        Version = version;
        State = state ?? null!;
        CreatedAt = createdAt;
    }
}
