using Rewardly.Domain.Entities;
using Rewardly.Infra.Persistence.Documents;

namespace Rewardly.Infra.Mapper;

public static class IdempotencyMapper
{
    public static IdempotencyDocument ToDocument(IdempotencyRecord record)
        => new IdempotencyDocument(
            record.IdempotencyKey,
            record.CommandType,
            record.RequestHash,
            record.Status,
            record.Response,
            record.CreatedAt,
            record.CompletedAt);

    public static IdempotencyRecord ToDomain(IdempotencyDocument document)
        => IdempotencyRecord.Restore(
            document.IdempotencyKey,
            document.CommandType,
            document.RequestHash,
            document.Status,
            document.Response,
            document.CreatedAt,
            document.CompletedAt);
}
