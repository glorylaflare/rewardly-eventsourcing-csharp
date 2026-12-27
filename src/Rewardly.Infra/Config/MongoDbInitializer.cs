using MongoDB.Driver;
using Rewardly.Infra.Persistence;
using Rewardly.Infra.Persistence.Documents;

namespace Rewardly.Infra.Config;

public sealed class MongoDbInitializer
{
    private readonly IMongoCollection<EventDocument> _eventCollection;
    private readonly IMongoCollection<IdempotencyDocument> _idempotencyCollection;

    public MongoDbInitializer(
        IMongoCollection<EventDocument> eventCollection, 
        IMongoCollection<IdempotencyDocument> idempotencyCollection)
    {
        _eventCollection = eventCollection;
        _idempotencyCollection = idempotencyCollection;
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

        CreateIndexModel<IdempotencyDocument>[] idempotencyIndexes = new[]
        {
            new CreateIndexModel<IdempotencyDocument>(
                Builders<IdempotencyDocument>.IndexKeys
                .Ascending(x => x.IdempotencyKey),
                new CreateIndexOptions 
                {
                    Unique = true,
                    Name = "UX_IdempotencyKey"
                })
        };

        Task eventKeys = _eventCollection.Indexes.CreateManyAsync(eventIndexes, cancellationToken);
        Task idempotencyKeys = _idempotencyCollection.Indexes.CreateManyAsync(idempotencyIndexes, cancellationToken);

        await Task.WhenAll(eventKeys, idempotencyKeys);
    }
}
