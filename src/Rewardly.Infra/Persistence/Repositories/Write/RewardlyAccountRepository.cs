using Microsoft.Extensions.Logging;
using Rewardly.Domain.Aggregates;
using Rewardly.Domain.Entities;
using Rewardly.Domain.Exceptions;
using Rewardly.Domain.Interfaces.v1;

namespace Rewardly.Infra.Persistence.Repositories.Write;

public sealed class RewardlyAccountRepository : IRepository<RewardlyAccount>
{
    private const int SnapshotInterval = 100;

    private static readonly string AggregateType = typeof(RewardlyAccount).FullName!;

    private readonly IEventStore _eventStore;
    private readonly ISnapshotStore _snapshotStore;
    private readonly ILogger<RewardlyAccountRepository> _logger;

    public RewardlyAccountRepository(
        IEventStore eventStore, 
        ISnapshotStore snapshotStore, 
        ILogger<RewardlyAccountRepository> logger)
    {
        _eventStore = eventStore;
        _snapshotStore = snapshotStore;
        _logger = logger;
    }

    public async Task<RewardlyAccount> FindOneAsync(Guid aggregateId, CancellationToken cancellationToken)
    {
        try
        {
            Snapshot? snapshot = await _snapshotStore.FindLatestAsync(aggregateId, AggregateType, cancellationToken);

            if (snapshot is not null)
            {
                RewardlyAccount account = RewardlyAccount.FromSnapshot(
                    snapshot.AggregateId, 
                    snapshot.Version, 
                    snapshot.State);

                IReadOnlyCollection<IEvent>? events = await _eventStore.LoadAsync(
                    aggregateId, 
                    snapshot.Version, 
                    cancellationToken);

                if (events.Count > 0)
                {
                    int expectedVersion = snapshot.Version + 1;

                    foreach (IEvent @event in events.OrderBy(e => e.Version))
                    {
                        if (@event.Version != expectedVersion)
                            throw new InvalidOperationException($"Invalid event sequence. Expected version {expectedVersion}, but received {@event.Version}.");

                        expectedVersion++;
                    }

                    account.LoadFromHistory(events);
                }

                return account;
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Não foi possível restaurar o snapshot para a conta {AggregateId}. Recorrendo ao histórico de eventos.", aggregateId);
        }

        IReadOnlyCollection<IEvent>? history = await _eventStore.LoadAsync(
            aggregateId,
            fromVersion: 0,
            cancellationToken);

        if (history.Count == 0)
            throw new AggregateNotFoundException(aggregateId);

        return RewardlyAccount.FromHistory(history);
    }

    public async Task SaveAsync(RewardlyAccount aggregate, CancellationToken cancellationToken)
    {
        IReadOnlyCollection<IEvent>? uncommittedEvents = aggregate.GetUncommittedEvents();

        if (uncommittedEvents.Count == 0)
            return;

        int expectedVersion = aggregate.Version - uncommittedEvents.Count;

        await _eventStore.SaveAsync(
            aggregate.Id, 
            expectedVersion, 
            uncommittedEvents, 
            cancellationToken);

        aggregate.ClearUncommittedEvents();

        await TryCreateSnapshotAsync(aggregate, cancellationToken);
    }

    private async Task TryCreateSnapshotAsync(RewardlyAccount aggregate, CancellationToken cancellationToken)
    {
        try
        {
            Snapshot? latestSnapshot = await _snapshotStore.FindLatestAsync(
                aggregate.Id,
                AggregateType,
                cancellationToken);

            int lastSnapshotVersion = latestSnapshot?.Version ?? 0;

            if (aggregate.Version - lastSnapshotVersion < SnapshotInterval)
                return;

            Snapshot snapshot = new Snapshot(
                aggregate.Id,
                AggregateType,
                aggregate.Version,
                aggregate.CreateSnapshotState(),
                DateTime.UtcNow);

            await _snapshotStore.SaveAsync(snapshot, cancellationToken);

            _logger.LogInformation("Snapshot criado para a conta {AggregateId} na versão {Version}.", aggregate.Id, aggregate.Version);

        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Não foi possível criar o snapshot para a conta {AggregateId} na versão {Version}.", aggregate.Id, aggregate.Version);
        }
    }
}
