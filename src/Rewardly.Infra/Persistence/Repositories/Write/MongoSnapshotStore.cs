using MongoDB.Driver;
using Rewardly.Domain.Entities;
using Rewardly.Domain.Interfaces.v1;
using Rewardly.Domain.Snapshots;
using Rewardly.Infra.Persistence.Documents;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Rewardly.Infra.Persistence.Repositories.Write;

public sealed class MongoSnapshotStore : ISnapshotStore
{
    private readonly IMongoCollection<SnapshotDocument> _collection;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    public MongoSnapshotStore(IMongoCollection<SnapshotDocument> collection)
    {
        _collection = collection;
    }

    public async Task<Snapshot?> FindLatestAsync(Guid aggregateId, string aggregateType, CancellationToken cancellationToken)
    {
        SnapshotDocument? document = await _collection
            .Find(x =>
                x.AggregateId == aggregateId &&
                x.AggregateType == aggregateType)
            .SortByDescending(x => x.Version)
            .FirstOrDefaultAsync(cancellationToken);

        if (document is null)
            return null;

        if (document.Version <= 0)
            throw new InvalidOperationException($"Invalid snapshot version. AggregateId: {aggregateId}");

        RewardlyAccountSnapshotState? state = JsonSerializer.Deserialize<RewardlyAccountSnapshotState>(
            document.State, JsonOptions);

        if (state is null)
            throw new InvalidOperationException($"Snapshot state could not be deserialized. AggregateId: {aggregateId}");

        return new Snapshot(
            document.AggregateId,
            document.AggregateType,
            document.Version,
            state,
            document.CreatedAt);
    }

    public async Task SaveAsync(Snapshot snapshot, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        string state = JsonSerializer.Serialize(
            snapshot.State, JsonOptions);

        SnapshotDocument document = new SnapshotDocument(
            snapshot.AggregateId, 
            snapshot.AggregateType, 
            snapshot.Version, 
            state, 
            snapshot.CreatedAt);

        await _collection.InsertOneAsync(
            document,
            cancellationToken: cancellationToken);
    }
}
