using Rewardly.Domain.Snapshots;

namespace Rewardly.Domain.Entities;

public sealed class Snapshot
{
    public Guid AggregateId { get; }
    public string AggregateType { get; }
    public int Version { get; }
    public RewardlyAccountSnapshotState State { get; }
    public DateTime CreatedAt { get; }

    public Snapshot(Guid aggregateId, string aggregateType, int version, RewardlyAccountSnapshotState state, DateTime createdAt)
    {
        if (aggregateId == Guid.Empty)
            throw new ArgumentException("AggregateId cannot be empty.", nameof(aggregateId));

        if (string.IsNullOrWhiteSpace(aggregateType))
            throw new ArgumentException("AggregateType cannot be empty.", nameof(aggregateType));

        if (version <= 0)
            throw new ArgumentOutOfRangeException(nameof(version));

        ArgumentNullException.ThrowIfNull(state);

        AggregateId = aggregateId;
        AggregateType = aggregateType;
        Version = version;
        State = state;
        CreatedAt = createdAt;
    }
}