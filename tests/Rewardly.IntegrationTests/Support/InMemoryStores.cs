using Rewardly.Application.Interfaces.Persistence;
using Rewardly.Application.Interfaces.Repositories.Read;
using Rewardly.Application.ReadModels;
using Rewardly.Application.Responses;
using Rewardly.Domain.Entities;
using Rewardly.Domain.Enums;
using Rewardly.Domain.Exceptions;
using Rewardly.Domain.Interfaces.v1;
using Rewardly.Infra.Mapper;
using Rewardly.Infra.Persistence;
using System.Collections.Concurrent;

namespace Rewardly.IntegrationTests.Support;

/// <summary>Event store em memória com a mesma semântica de versão esperada do MongoEventStore.</summary>
public sealed class InMemoryEventStore : IEventStore
{
    private readonly object _gate = new();
    private readonly List<EventDocument> _documents = new();

    /// <summary>Gancho executado antes da validação/gravação; permite coordenar requisições concorrentes sem Sleep.</summary>
    public Func<Guid, int, Task>? BeforeSave { get; set; }

    public int Count(Guid aggregateId)
    {
        lock (_gate)
            return _documents.Count(d => d.AggregateId == aggregateId);
    }

    public void AddRaw(IEnumerable<EventDocument> documents)
    {
        lock (_gate)
            _documents.AddRange(documents);
    }

    public async Task SaveAsync(Guid aggregateId, int expectedVersion, IEnumerable<IEvent> uncommittedEvents, CancellationToken cancellationToken)
    {
        List<EventDocument> documents = uncommittedEvents.Select(EventMapper.ToDocument).ToList();

        if (documents.Count == 0)
            return;

        if (BeforeSave is not null)
            await BeforeSave(aggregateId, expectedVersion);

        lock (_gate)
        {
            int current = _documents.Where(d => d.AggregateId == aggregateId).Select(d => d.Version).DefaultIfEmpty(0).Max();

            if (current != expectedVersion)
                throw new ConcurrencyException(aggregateId, expectedVersion, current);

            _documents.AddRange(documents);
        }
    }

    public Task<IReadOnlyCollection<IEvent>> LoadAsync(Guid aggregateId, int fromVersion, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            IReadOnlyCollection<IEvent> events = _documents
                .Where(d => d.AggregateId == aggregateId && d.Version > fromVersion)
                .OrderBy(d => d.Version)
                .Select(EventMapper.ToDomainEvent)
                .ToList();

            return Task.FromResult(events);
        }
    }

    public Task<IReadOnlyCollection<Guid>> FindAccountsWithPotentiallyExpiredPointsAsync(DateTime expirationCutoff, int batchSize, int skip, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            IReadOnlyCollection<Guid> ids = _documents
                .Where(d => d.EventType == "PointsCredited" && d.OccurredAt <= expirationCutoff)
                .Select(d => d.AggregateId)
                .Distinct()
                .OrderBy(id => id)
                .Skip(skip)
                .Take(batchSize)
                .ToList();

            return Task.FromResult(ids);
        }
    }
}

public sealed class InMemorySnapshotStore : ISnapshotStore
{
    private readonly ConcurrentBag<Snapshot> _snapshots = new();

    public IReadOnlyCollection<Snapshot> All => _snapshots.ToArray();

    public Task<Snapshot?> FindLatestAsync(Guid aggregateId, string aggregateType, CancellationToken cancellationToken)
        => Task.FromResult(_snapshots
            .Where(s => s.AggregateId == aggregateId && s.AggregateType == aggregateType)
            .OrderByDescending(s => s.Version)
            .FirstOrDefault());

    public Task SaveAsync(Snapshot snapshot, CancellationToken cancellationToken)
    {
        _snapshots.Add(snapshot);
        return Task.CompletedTask;
    }
}

public sealed class InMemoryIdempotencyStore : IIdempotencyStore
{
    private readonly object _gate = new();
    private readonly Dictionary<string, IdempotencyRecord> _records = new();

    public Task<bool> TryAcquireAsync(IdempotencyRecord record, CancellationToken cancellationToken)
    {
        lock (_gate)
            return Task.FromResult(_records.TryAdd(record.IdempotencyKey, Copy(record)));
    }

    private static IdempotencyRecord Copy(IdempotencyRecord r)
        => IdempotencyRecord.Restore(r.IdempotencyKey, r.CommandType, r.RequestHash, r.Status, r.Response, r.CreatedAt, r.CompletedAt);

    public Task<IdempotencyRecord?> FindAsync(string idempotencyKey, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            if (!_records.TryGetValue(idempotencyKey, out IdempotencyRecord? record))
                return Task.FromResult<IdempotencyRecord?>(null);

            // Cópia para refletir a leitura de um documento persistido
            return Task.FromResult<IdempotencyRecord?>(IdempotencyRecord.Restore(
                record.IdempotencyKey, record.CommandType, record.RequestHash, record.Status, record.Response, record.CreatedAt, record.CompletedAt));
        }
    }

    public Task CompleteAsync(IdempotencyRecord record, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            if (!_records.TryGetValue(record.IdempotencyKey, out IdempotencyRecord? stored) || stored.Status != IdempotencyStatus.Processing)
                throw new InvalidOperationException($"Idempotency record '{record.IdempotencyKey}' could not be completed.");

            _records[record.IdempotencyKey] = IdempotencyRecord.Restore(
                record.IdempotencyKey, record.CommandType, record.RequestHash, record.Status, record.Response, record.CreatedAt, record.CompletedAt);
        }

        return Task.CompletedTask;
    }

    public Task ReleaseAsync(string idempotencyKey, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            if (_records.TryGetValue(idempotencyKey, out IdempotencyRecord? record) && record.Status == IdempotencyStatus.Processing)
                _records.Remove(idempotencyKey);
        }

        return Task.CompletedTask;
    }
}

/// <summary>Read model em memória; espelha o repositório SQL, que localiza contas por UserId.</summary>
public sealed class InMemoryRewardAccountRepository : IRewardAccountRepository
{
    private readonly object _gate = new();
    private readonly List<RewardAccount> _accounts = new();

    public Task AddAsync(RewardAccount account, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            // Espelha o INSERT ... WHERE NOT EXISTS do repositório SQL: reinserir o mesmo Id é um no-op
            if (_accounts.All(a => a.Id != account.Id))
                _accounts.Add(Copy(account));
        }

        return Task.CompletedTask;
    }

    public Task<RewardAccount?> FindByUserIdAsync(Guid userId, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            RewardAccount? account = _accounts.FirstOrDefault(a => a.UserId == userId);
            return Task.FromResult(account is null ? null : Copy(account));
        }
    }

    public Task<RewardAccount?> FindByAggregateIdAsync(Guid aggregateId, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            RewardAccount? account = _accounts.FirstOrDefault(a => a.Id == aggregateId);
            return Task.FromResult(account is null ? null : Copy(account));
        }
    }

    public Task UpdateAsync(RewardAccount account, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            int index = _accounts.FindIndex(a => a.Id == account.Id);

            if (index < 0)
                throw new InvalidOperationException($"Reward account '{account.Id}' was not found in the read model.");

            _accounts[index] = Copy(account);
        }

        return Task.CompletedTask;
    }

    public void ApplyBalanceChange(Guid accountId, int change, DateTime occurredAt)
    {
        lock (_gate)
        {
            int index = _accounts.FindIndex(a => a.Id == accountId);

            if (index < 0)
                throw new InvalidOperationException($"Reward account '{accountId}' was not found.");

            RewardAccount copy = Copy(_accounts[index]);
            copy.UpdateBalance(change, occurredAt);
            _accounts[index] = copy;
        }
    }

    private static RewardAccount Copy(RewardAccount a)
        => new(a.Id, a.UserId, a.Balance, a.Status, a.CreatedAt, a.UpdatedAt);
}

/// <summary>Espelha o RewardProjectionRepository: transação idempotente por Id + ajuste de saldo, falhando se a conta não existir.</summary>
public sealed class InMemoryRewardProjectionRepository : IRewardProjectionRepository
{
    private readonly InMemoryRewardAccountRepository _accounts;
    private readonly InMemoryRewardTransactionRepository _transactions;
    private readonly object _gate = new();

    public InMemoryRewardProjectionRepository(InMemoryRewardAccountRepository accounts, InMemoryRewardTransactionRepository transactions)
    {
        _accounts = accounts;
        _transactions = transactions;
    }

    public async Task ApplyTransactionAsync(RewardTransaction transaction, int balanceChange, CancellationToken cancellationToken)
    {
        if (await _accounts.FindByAggregateIdAsync(transaction.AccountId, cancellationToken) is null)
            throw new InvalidOperationException($"Reward account '{transaction.AccountId}' was not found.");

        lock (_gate)
        {
            if (!_transactions.TryAddIfAbsent(transaction))
                return;

            _accounts.ApplyBalanceChange(transaction.AccountId, balanceChange, transaction.OccurredAt);
        }
    }
}

public sealed class InMemoryRewardTransactionRepository : IRewardTransactionRepository
{
    private readonly object _gate = new();
    private readonly List<RewardTransaction> _transactions = new();

    public bool TryAddIfAbsent(RewardTransaction transaction)
    {
        lock (_gate)
        {
            if (_transactions.Any(t => t.Id == transaction.Id))
                return false;

            _transactions.Add(transaction);
            return true;
        }
    }

    public Task AddAsync(RewardTransaction transaction, CancellationToken cancellationToken)
    {
        lock (_gate)
            _transactions.Add(transaction);

        return Task.CompletedTask;
    }

    public Task<PagedResult<RewardTransaction>> FindAsync(Guid accountId, int page, int pageSize, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            List<RewardTransaction> all = _transactions.Where(t => t.AccountId == accountId).OrderByDescending(t => t.OccurredAt).ToList();
            IReadOnlyCollection<RewardTransaction> items = all.Skip((page - 1) * pageSize).Take(pageSize).ToList();
            return Task.FromResult(new PagedResult<RewardTransaction>(items, all.Count));
        }
    }
}
