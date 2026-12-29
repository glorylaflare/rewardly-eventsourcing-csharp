using MongoDB.Driver;
using Rewardly.Infra.Persistence;
using Rewardly.Infra.Persistence.Documents;

namespace Rewardly.Infra.Config;

public sealed class MongoDbInitializer
{
    private readonly IMongoCollection<EventDocument> _eventCollection;
    private readonly IMongoCollection<IdempotencyDocument> _idempotencyCollection;
    private readonly IMongoCollection<SnapshotDocument> _snapshotCollection;

    public MongoDbInitializer(
        IMongoCollection<EventDocument> eventCollection,
        IMongoCollection<IdempotencyDocument> idempotencyCollection,
        IMongoCollection<SnapshotDocument> snapshotCollection)
    {
        _eventCollection = eventCollection;
        _idempotencyCollection = idempotencyCollection;
        _snapshotCollection = snapshotCollection;
    }

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        CreateIndexModel<EventDocument>[] eventIndexes = new[]
        {
            new CreateIndexModel<EventDocument>(
                Builders<EventDocument>.IndexKeys
                    .Ascending(e => e.AggregateId)
                    .Ascending(e => e.Version),
                new CreateIndexOptions
                {
                    Unique = true,
                    Name = "UX_AggregateId_Version"
                }),

            new CreateIndexModel<EventDocument>(
                Builders<EventDocument>.IndexKeys
                    .Ascending(e => e.EventType)
                    .Ascending(e => e.OccurredAt)
                    .Ascending(e => e.AggregateId),
                new CreateIndexOptions
                {
                    Name = "IX_EventType_OccurredAt_AggregateId"
                })
        };

        CreateIndexModel<IdempotencyDocument> idempotencyIndex = new(
            Builders<IdempotencyDocument>.IndexKeys
                .Ascending(x => x.IdempotencyKey),
            new CreateIndexOptions
            {
                Unique = true,
                Name = "UX_IdempotencyKey"
            });

        CreateIndexModel<SnapshotDocument> snapshotIndex = new(
            Builders<SnapshotDocument>.IndexKeys
                .Ascending(x => x.AggregateId)
                .Ascending(x => x.AggregateType)
                .Descending(x => x.Version),
            new CreateIndexOptions
            {
                Unique = true,
                Name = "UX_Snapshot_AggregateType_Version"
            });

        Task eventKeys = _eventCollection.Indexes.CreateManyAsync(eventIndexes, cancellationToken);
        Task idempotencyKey = _idempotencyCollection.Indexes.CreateOneAsync(idempotencyIndex, cancellationToken: cancellationToken);
        Task snapshotKey = _snapshotCollection.Indexes.CreateOneAsync(snapshotIndex, cancellationToken: cancellationToken);

        await Task.WhenAll(eventKeys, idempotencyKey, snapshotKey);
    }
}
