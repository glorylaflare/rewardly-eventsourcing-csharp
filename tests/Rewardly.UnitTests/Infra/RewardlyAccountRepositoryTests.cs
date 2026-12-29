using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Rewardly.Domain.Aggregates;
using Rewardly.Domain.DomainEvents.v1;
using Rewardly.Domain.Entities;
using Rewardly.Domain.Enums;
using Rewardly.Domain.Exceptions;
using Rewardly.Domain.Interfaces.v1;
using Rewardly.Infra.Persistence.Repositories.Write;
using Rewardly.UnitTests.Support;

namespace Rewardly.UnitTests.Infra;

public class RewardlyAccountRepositoryTests
{
    private static readonly string AggregateType = typeof(RewardlyAccount).FullName!;

    private readonly IEventStore _eventStore = Substitute.For<IEventStore>();
    private readonly ISnapshotStore _snapshotStore = Substitute.For<ISnapshotStore>();
    private readonly ListLogger<RewardlyAccountRepository> _logger = new();
    private readonly RewardlyAccountRepository _repository;

    public RewardlyAccountRepositoryTests()
    {
        _repository = new RewardlyAccountRepository(_eventStore, _snapshotStore, _logger);
    }

    private static IReadOnlyCollection<IEvent> History(IEnumerable<IEvent> events, int fromVersion = 0)
        => events.Where(e => e.Version > fromVersion).ToList();

    private void ArrangeEvents(Guid id, List<IEvent> events)
        => _eventStore.LoadAsync(id, Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(call => History(events, (int)call[1]));

    #region FindOne

    [Fact]
    public async Task FindOneAsync_WithoutSnapshot_ShouldRebuildFromFullHistory()
    {
        (RewardlyAccount original, List<IEvent> events) = Accounts.WithHistory(12);
        ArrangeEvents(original.Id, events);
        _snapshotStore.FindLatestAsync(original.Id, AggregateType, Arg.Any<CancellationToken>()).Returns((Snapshot?)null);

        RewardlyAccount account = await _repository.FindOneAsync(original.Id, default);

        Accounts.AssertEquivalent(original, account);
        await _eventStore.Received(1).LoadAsync(original.Id, 0, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task FindOneAsync_WithSnapshot_ShouldLoadOnlyEventsAfterSnapshotAndMatchFullReplay()
    {
        (RewardlyAccount original, List<IEvent> events) = Accounts.WithHistory(105);
        RewardlyAccount at100 = RewardlyAccount.FromHistory(events.Take(100));
        ArrangeEvents(original.Id, events);
        _snapshotStore.FindLatestAsync(original.Id, AggregateType, Arg.Any<CancellationToken>())
            .Returns(new Snapshot(original.Id, AggregateType, 100, at100.CreateSnapshotState(), DateTime.UtcNow));

        RewardlyAccount account = await _repository.FindOneAsync(original.Id, default);

        Accounts.AssertEquivalent(original, account);
        await _eventStore.Received(1).LoadAsync(original.Id, 100, Arg.Any<CancellationToken>());
        await _eventStore.DidNotReceive().LoadAsync(original.Id, 0, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task FindOneAsync_WithSnapshotAndNoTail_ShouldReturnSnapshotState()
    {
        (RewardlyAccount original, List<IEvent> events) = Accounts.WithHistory(10);
        ArrangeEvents(original.Id, events);
        _snapshotStore.FindLatestAsync(original.Id, AggregateType, Arg.Any<CancellationToken>())
            .Returns(new Snapshot(original.Id, AggregateType, 10, original.CreateSnapshotState(), DateTime.UtcNow));

        RewardlyAccount account = await _repository.FindOneAsync(original.Id, default);

        Accounts.AssertEquivalent(original, account);
    }

    [Fact]
    public async Task FindOneAsync_WhenSnapshotStoreFails_ShouldFallbackToFullHistoryAndLogWarning()
    {
        (RewardlyAccount original, List<IEvent> events) = Accounts.WithHistory(5);
        ArrangeEvents(original.Id, events);
        _snapshotStore.FindLatestAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns<Snapshot?>(_ => throw new InvalidOperationException("corrupted snapshot"));

        RewardlyAccount account = await _repository.FindOneAsync(original.Id, default);

        Accounts.AssertEquivalent(original, account);
        Assert.Contains(_logger.Entries, e => e.Level == LogLevel.Warning && e.Exception is InvalidOperationException);
    }

    [Fact]
    public async Task FindOneAsync_WhenTailHasVersionGap_ShouldFallbackToFullHistory()
    {
        (RewardlyAccount original, List<IEvent> events) = Accounts.WithHistory(8);
        RewardlyAccount at5 = RewardlyAccount.FromHistory(events.Take(5));
        _snapshotStore.FindLatestAsync(original.Id, AggregateType, Arg.Any<CancellationToken>())
            .Returns(new Snapshot(original.Id, AggregateType, 5, at5.CreateSnapshotState(), DateTime.UtcNow));
        List<IEvent> brokenTail = events.Where(e => e.Version > 5 && e.Version != 7).ToList();
        _eventStore.LoadAsync(original.Id, 5, Arg.Any<CancellationToken>()).Returns(brokenTail);
        _eventStore.LoadAsync(original.Id, 0, Arg.Any<CancellationToken>()).Returns(events);

        RewardlyAccount account = await _repository.FindOneAsync(original.Id, default);

        Accounts.AssertEquivalent(original, account);
    }

    [Fact]
    public async Task FindOneAsync_WhenCancelled_ShouldNotSwallowCancellation()
    {
        _snapshotStore.FindLatestAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns<Snapshot?>(_ => throw new OperationCanceledException());

        await Assert.ThrowsAsync<OperationCanceledException>(() => _repository.FindOneAsync(Guid.NewGuid(), default));

        await _eventStore.DidNotReceiveWithAnyArgs().LoadAsync(default, default, default);
    }

    [Fact]
    public async Task FindOneAsync_WithoutEvents_ShouldThrowAggregateNotFound()
    {
        Guid id = Guid.NewGuid();
        _eventStore.LoadAsync(id, 0, Arg.Any<CancellationToken>()).Returns(Array.Empty<IEvent>());

        await Assert.ThrowsAsync<AggregateNotFoundException>(() => _repository.FindOneAsync(id, default));
    }

    [Fact]
    public async Task FindOneAsync_WhenEventStoreIsDown_ShouldPropagate()
    {
        _eventStore.LoadAsync(Arg.Any<Guid>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns<IReadOnlyCollection<IEvent>>(_ => throw new TimeoutException("mongo down"));

        await Assert.ThrowsAsync<TimeoutException>(() => _repository.FindOneAsync(Guid.NewGuid(), default));
    }

    #endregion

    #region Save

    [Fact]
    public async Task SaveAsync_WithoutUncommittedEvents_ShouldNotTouchStores()
    {
        (RewardlyAccount account, _) = Accounts.WithHistory(2);
        account.ClearUncommittedEvents();

        await _repository.SaveAsync(account, default);

        Assert.Empty(_eventStore.ReceivedCalls());
        Assert.Empty(_snapshotStore.ReceivedCalls());
    }

    [Fact]
    public async Task SaveAsync_ShouldSendExpectedVersionPersistAndClearUncommittedEvents()
    {
        RewardlyAccount account = Accounts.New();
        account.ClearUncommittedEvents();
        RewardlyAccount loaded = RewardlyAccount.FromSnapshot(account.Id, account.Version, account.CreateSnapshotState());
        loaded.CreditPoint(10, "a");
        loaded.CreditPoint(10, "b");
        using CancellationTokenSource cts = new();
        int sentEvents = -1;
        _eventStore.SaveAsync(Arg.Any<Guid>(), Arg.Any<int>(), Arg.Do<IEnumerable<IEvent>>(e => sentEvents = e.Count()), Arg.Any<CancellationToken>())
            .Returns(Task.CompletedTask);

        await _repository.SaveAsync(loaded, cts.Token);

        await _eventStore.Received(1).SaveAsync(loaded.Id, Arg.Is<int>(1), Arg.Any<IEnumerable<IEvent>>(), cts.Token);
        Assert.Equal(2, sentEvents);
        Assert.Empty(loaded.GetUncommittedEvents());
    }

    [Fact]
    public async Task SaveAsync_WhenEventStoreFails_ShouldKeepUncommittedEventsAndSkipSnapshot()
    {
        RewardlyAccount account = Accounts.New();
        _eventStore.SaveAsync(Arg.Any<Guid>(), Arg.Any<int>(), Arg.Any<IEnumerable<IEvent>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException(new ConcurrencyException(account.Id, 0, 1)));

        await Assert.ThrowsAsync<ConcurrencyException>(() => _repository.SaveAsync(account, default));

        Assert.Single(account.GetUncommittedEvents());
        Assert.Empty(_snapshotStore.ReceivedCalls());
    }

    [Fact]
    public async Task SaveAsync_BelowSnapshotInterval_ShouldNotCreateSnapshot()
    {
        (RewardlyAccount account, _) = Accounts.WithHistory(99);
        _snapshotStore.FindLatestAsync(account.Id, AggregateType, Arg.Any<CancellationToken>()).Returns((Snapshot?)null);

        await _repository.SaveAsync(account, default);

        await _snapshotStore.DidNotReceiveWithAnyArgs().SaveAsync(default!, default);
    }

    [Fact]
    public async Task SaveAsync_AtSnapshotInterval_ShouldCreateSnapshotWithPersistedStateAfterEventStoreSave()
    {
        (RewardlyAccount account, _) = Accounts.WithHistory(100);
        int expectedBalance = account.Balance.Value;
        _snapshotStore.FindLatestAsync(account.Id, AggregateType, Arg.Any<CancellationToken>()).Returns((Snapshot?)null);
        List<string> order = new();
        _eventStore.SaveAsync(Arg.Any<Guid>(), Arg.Any<int>(), Arg.Any<IEnumerable<IEvent>>(), Arg.Any<CancellationToken>())
            .Returns(_ => { order.Add("events"); return Task.CompletedTask; });
        Snapshot? saved = null;
        _snapshotStore.SaveAsync(Arg.Do<Snapshot>(s => { order.Add("snapshot"); saved = s; }), Arg.Any<CancellationToken>()).Returns(Task.CompletedTask);

        await _repository.SaveAsync(account, default);

        Assert.Equal(new[] { "events", "snapshot" }, order);
        Assert.NotNull(saved);
        Assert.Equal(100, saved!.Version);
        Assert.Equal(AggregateType, saved.AggregateType);
        Assert.Equal(account.Id, saved.AggregateId);
        Assert.Equal(expectedBalance, saved.State.Balance);
    }

    [Fact]
    public async Task SaveAsync_WhenMultipleEventsCrossTheInterval_ShouldStillSnapshot()
    {
        (RewardlyAccount account, List<IEvent> events) = Accounts.WithHistory(98);
        RewardlyAccount loaded = RewardlyAccount.FromHistory(events);
        for (int i = 0; i < 5; i++)
            loaded.CreditPoint(1, "x");
        _snapshotStore.FindLatestAsync(loaded.Id, AggregateType, Arg.Any<CancellationToken>()).Returns((Snapshot?)null);

        await _repository.SaveAsync(loaded, default);

        await _snapshotStore.Received(1).SaveAsync(Arg.Is<Snapshot>(s => s.Version == 103), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SaveAsync_ShouldMeasureIntervalFromLastSnapshotNotFromModulo()
    {
        (RewardlyAccount account, _) = Accounts.WithHistory(150);
        _snapshotStore.FindLatestAsync(account.Id, AggregateType, Arg.Any<CancellationToken>())
            .Returns(new Snapshot(account.Id, AggregateType, 100, account.CreateSnapshotState(), DateTime.UtcNow));

        await _repository.SaveAsync(account, default);

        await _snapshotStore.DidNotReceiveWithAnyArgs().SaveAsync(default!, default);
    }

    [Fact]
    public async Task SaveAsync_WhenSnapshotFails_ShouldStillSucceedAndLogWarning()
    {
        (RewardlyAccount account, _) = Accounts.WithHistory(100);
        _snapshotStore.FindLatestAsync(account.Id, AggregateType, Arg.Any<CancellationToken>()).Returns((Snapshot?)null);
        _snapshotStore.SaveAsync(Arg.Any<Snapshot>(), Arg.Any<CancellationToken>()).Returns(Task.FromException(new InvalidOperationException("duplicate key")));

        await _repository.SaveAsync(account, default);

        Assert.Empty(account.GetUncommittedEvents());
        Assert.Contains(_logger.Entries, e => e.Level == LogLevel.Warning && e.Exception is InvalidOperationException);
    }

    [Fact]
    public async Task SaveAsync_WhenSnapshotLookupFails_ShouldStillSucceed()
    {
        (RewardlyAccount account, _) = Accounts.WithHistory(3);
        _snapshotStore.FindLatestAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns<Snapshot?>(_ => throw new TimeoutException());

        await _repository.SaveAsync(account, default);

        Assert.Empty(account.GetUncommittedEvents());
    }

    #endregion
}
