using MongoDB.Driver;
using Rewardly.Application.Interfaces.Persistence;
using Rewardly.Domain.Entities;
using Rewardly.Domain.Enums;
using Rewardly.Infra.Mapper;
using Rewardly.Infra.Persistence.Documents;

namespace Rewardly.Infra.Persistence.Repositories.Write;

public sealed class MongoIdempotencyStore : IIdempotencyStore
{
    private readonly IMongoCollection<IdempotencyDocument> _collection;

    public MongoIdempotencyStore(
        IMongoCollection<IdempotencyDocument> collection)
    {
        _collection = collection;
    }

    public async Task<bool> TryAcquireAsync(IdempotencyRecord record, CancellationToken cancellationToken)
    {
        IdempotencyDocument document = IdempotencyMapper.ToDocument(record);

        try
        {
            await _collection.InsertOneAsync(
                document, 
                cancellationToken: cancellationToken);

            return true;
        }
        catch (MongoWriteException exception) when (exception.WriteError?.Category == ServerErrorCategory.DuplicateKey)
        {
            return false;
        }
    }

    public async Task<IdempotencyRecord?> FindAsync(string idempotencyKey, CancellationToken cancellationToken)
    {
        IdempotencyDocument? document = await _collection
            .Find(x => x.IdempotencyKey == idempotencyKey)
            .FirstOrDefaultAsync(cancellationToken);

        return document is null ? null : IdempotencyMapper.ToDomain(document);
    }

    public async Task CompleteAsync(IdempotencyRecord record, CancellationToken cancellationToken)
    {
        IdempotencyDocument document = IdempotencyMapper.ToDocument(record);

        FilterDefinition<IdempotencyDocument> filter =
            Builders<IdempotencyDocument>.Filter.And(
                Builders<IdempotencyDocument>.Filter.Eq(
                    x => x.IdempotencyKey, record.IdempotencyKey),
                Builders<IdempotencyDocument>.Filter.Eq(
                    x => x.Status, IdempotencyStatus.Processing));

        UpdateDefinition<IdempotencyDocument> update =
            Builders<IdempotencyDocument>.Update
                .Set(x => x.Status, document.Status)
                .Set(x => x.Response, document.Response)
                .Set(x => x.CompletedAt, document.CompletedAt);

        UpdateResult result = await _collection.UpdateOneAsync(
            filter,
            update,
            cancellationToken: cancellationToken);

        if (result.MatchedCount == 0)
            throw new InvalidOperationException($"Idempotency record '{record.IdempotencyKey}' could not be completed.");
    }

    public async Task ReleaseAsync(string idempotencyKey, CancellationToken cancellationToken)
    {
        FilterDefinition<IdempotencyDocument> filter =
            Builders<IdempotencyDocument>.Filter.And(
                Builders<IdempotencyDocument>.Filter.Eq(
                    x => x.IdempotencyKey, idempotencyKey),
                Builders<IdempotencyDocument>.Filter.Eq(
                    x => x.Status, IdempotencyStatus.Processing));

        await _collection.DeleteOneAsync(
            filter,
            cancellationToken);
    }
}
