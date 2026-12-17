using MongoDB.Driver;
using Rewardly.Infra.Persistence;

namespace Rewardly.Infra.Config;

public sealed class MongoDbInitializer
{
    private readonly IMongoCollection<EventDocument> _collection;

    public MongoDbInitializer(IMongoCollection<EventDocument> collection)
    {
        _collection = collection;
    }

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        CreateIndexModel<EventDocument>[] indexes = new[]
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

        await _collection.Indexes.CreateManyAsync(indexes, cancellationToken);
    }
}
