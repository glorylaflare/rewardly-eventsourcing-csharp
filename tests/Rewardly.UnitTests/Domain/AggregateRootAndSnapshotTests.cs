using Rewardly.Domain.Abstractions;
using Rewardly.Domain.Aggregates;
using Rewardly.Domain.DomainEvents.v1;
using Rewardly.Domain.Entities;
using Rewardly.Domain.Enums;
using Rewardly.Domain.Errors;
using Rewardly.Domain.Exceptions;
using Rewardly.Domain.Interfaces.v1;
using Rewardly.Domain.Snapshots;
using Rewardly.UnitTests.Support;

namespace Rewardly.UnitTests.Domain;

public class AggregateRootTests
{
    private sealed class UnknownEvent : DomainEvent
    {
        public UnknownEvent(Guid aggregateId) : base(aggregateId) { }
    }

    private sealed class FakeAggregate : AggregateRoot
    {
        public int Applied { get; private set; }
        public bool FailOnNext { get; set; }

        public void Raise(IEvent @event) => RaiseEvent(@event);
        public void SetId(Guid id) => Id = id;

        private void Apply(AccountCreated @event)
        {
            Id = @event.AggregateId;
            Applied++;
        }

        private void Apply(AccountBlocked @event)
        {
            if (FailOnNext)
                throw new DomainException("fail", "FAIL");

            Applied++;
        }
    }

    [Fact]
    public void RaiseEvent_ShouldAssignSequentialVersionsApplyAndTrackUncommitted()
    {
        FakeAggregate aggregate = new();
        Guid id = Guid.NewGuid();

        aggregate.Raise(new AccountCreated(id, Guid.NewGuid()));
        aggregate.Raise(new AccountBlocked(id, "r"));

        Assert.Equal(new[] { 1, 2 }, aggregate.GetUncommittedEvents().Select(e => e.Version).ToArray());
        Assert.Equal(2, aggregate.Version);
        Assert.Equal(2, aggregate.Applied);
    }

    [Fact]
    public void ClearUncommittedEvents_ShouldKeepStateAndVersion()
    {
        RewardlyAccount account = Accounts.WithBalance(10);

        account.ClearUncommittedEvents();

        Assert.Empty(account.GetUncommittedEvents());
        Assert.Equal(2, account.Version);
        Assert.Equal(10, account.Balance.Value);
    }

    [Fact]
    public void RaiseEvent_WithoutApplyMethod_ShouldThrowAndNotTrackEvent()
    {
        FakeAggregate aggregate = new();

        Assert.Throws<InvalidOperationException>(() => aggregate.Raise(new UnknownEvent(Guid.NewGuid())));

        Assert.Empty(aggregate.GetUncommittedEvents());
        Assert.Equal(0, aggregate.Version);
    }

    [Fact]
    public void RaiseEvent_WhenApplyThrows_ShouldNotTrackEventNorAdvanceVersion()
    {
        FakeAggregate aggregate = new();
        Guid id = Guid.NewGuid();
        aggregate.Raise(new AccountCreated(id, Guid.NewGuid()));
        aggregate.FailOnNext = true;

        DomainAssert.FailsWith("FAIL", () => aggregate.Raise(new AccountBlocked(id, "r")));

        Assert.Equal(1, aggregate.Version);
        Assert.Single(aggregate.GetUncommittedEvents());
    }

    [Fact]
    public void LoadFromHistory_WithNullEvents_ShouldThrow()
        => Assert.Throws<ArgumentNullException>(() => new FakeAggregate().LoadFromHistory(null!));

    [Fact]
    public void LoadFromHistory_WithUncommittedEvents_ShouldThrow()
    {
        RewardlyAccount account = Accounts.New();

        Assert.Throws<InvalidOperationException>(() => account.LoadFromHistory(Array.Empty<IEvent>()));
    }

    [Fact]
    public void LoadFromHistory_WithOrderedEvents_ShouldRebuildWithoutUncommittedEvents()
    {
        (RewardlyAccount original, List<IEvent> events) = Accounts.WithHistory(10);

        RewardlyAccount rebuilt = RewardlyAccount.FromHistory(events);

        Accounts.AssertEquivalent(original, rebuilt);
        Assert.Empty(rebuilt.GetUncommittedEvents());
    }

    [Fact]
    public void FromHistory_WithEmptyHistory_ShouldThrow()
        => Assert.Throws<InvalidOperationException>(() => RewardlyAccount.FromHistory(Array.Empty<IEvent>()));

    [Fact]
    public void FromHistory_WithVersionGap_ShouldThrow()
    {
        (_, List<IEvent> events) = Accounts.WithHistory(4);
        events.RemoveAt(2);

        Assert.Throws<InvalidOperationException>(() => RewardlyAccount.FromHistory(events));
    }

    [Fact]
    public void FromHistory_WithDuplicatedVersion_ShouldThrow()
    {
        (_, List<IEvent> events) = Accounts.WithHistory(3);
        events.Insert(2, events[1]);

        Assert.Throws<InvalidOperationException>(() => RewardlyAccount.FromHistory(events));
    }

    [Fact]
    public void FromHistory_WithOutOfOrderEvents_ShouldThrow()
    {
        (_, List<IEvent> events) = Accounts.WithHistory(4);
        events.Reverse();

        Assert.Throws<InvalidOperationException>(() => RewardlyAccount.FromHistory(events));
    }

    [Fact]
    public void FromHistory_WithEventFromAnotherAggregate_ShouldThrow()
    {
        (_, List<IEvent> a) = Accounts.WithHistory(1);
        (_, List<IEvent> b) = Accounts.WithHistory(2);

        Assert.Throws<InvalidOperationException>(() => RewardlyAccount.FromHistory(new[] { a[0], b[1] }));
    }

    [Fact]
    public void FullReplay_ShouldMatchOriginalAggregateAfterRepresentativeSequence()
    {
        RewardlyAccount account = Accounts.New();
        account.CreditPoint(100, "a");
        account.CreditPoint(50, "b");
        account.DebitPoints(120, "c");
        account.RewardRedeem(Guid.NewGuid(), 10);
        account.Block("fraud");

        RewardlyAccount rebuilt = RewardlyAccount.FromHistory(account.GetUncommittedEvents());

        Accounts.AssertEquivalent(account, rebuilt);
        Assert.Equal(6, rebuilt.Version);
        Assert.Equal(20, rebuilt.Balance.Value);
        Assert.Equal(AccountStatus.Blocked, rebuilt.Status);
        Assert.Equal(new[] { 0, 20 }, rebuilt.PointsLots.Select(l => l.RemainingPoints).ToArray());
    }
}

public class SnapshotTests
{
    [Fact]
    public void CreateSnapshotState_ShouldExportStateAndPreserveLotOrder()
    {
        RewardlyAccount account = Accounts.New();
        account.CreditPoint(100, "a");
        account.CreditPoint(200, "b");
        account.DebitPoints(150, "c");

        RewardlyAccountSnapshotState state = account.CreateSnapshotState();

        Assert.Equal(account.UserId, state.UserId);
        Assert.Equal(150, state.Balance);
        Assert.Equal(AccountStatus.Active, state.Status);
        Assert.Equal(account.PointsLots.Select(l => l.Id), state.PointsLots.Select(l => l.Id));
        Assert.Equal(new[] { 0, 150 }, state.PointsLots.Select(l => l.RemainingPoints).ToArray());
        Assert.Equal(new[] { 100, 200 }, state.PointsLots.Select(l => l.Points).ToArray());
        Assert.Equal(account.PointsLots.Select(l => l.CreditedAt), state.PointsLots.Select(l => l.CreditedAt));
    }

    [Fact]
    public void FromSnapshot_ShouldRestoreAllFieldsAndVersionWithoutUncommittedEvents()
    {
        (RewardlyAccount original, _) = Accounts.WithHistory(20);

        RewardlyAccount restored = RewardlyAccount.FromSnapshot(original.Id, original.Version, original.CreateSnapshotState());

        Accounts.AssertEquivalent(original, restored);
        Assert.Empty(restored.GetUncommittedEvents());
    }

    [Fact]
    public void FromSnapshot_WithInvalidArguments_ShouldThrow()
    {
        RewardlyAccountSnapshotState state = Accounts.New().CreateSnapshotState();

        Assert.Throws<ArgumentNullException>(() => RewardlyAccount.FromSnapshot(Guid.NewGuid(), 1, null!));
        Assert.Throws<ArgumentException>(() => RewardlyAccount.FromSnapshot(Guid.Empty, 1, state));
        Assert.Throws<ArgumentOutOfRangeException>(() => RewardlyAccount.FromSnapshot(Guid.NewGuid(), 0, state));
        Assert.Throws<ArgumentOutOfRangeException>(() => RewardlyAccount.FromSnapshot(Guid.NewGuid(), -1, state));
    }

    [Fact]
    public void FromSnapshot_WithInvalidLot_ShouldThrow()
    {
        var state = new RewardlyAccountSnapshotState(Guid.NewGuid(), 0, AccountStatus.Active,
            new[] { new PointsLotSnapshotState(Guid.NewGuid(), 10, 11, DateTime.UtcNow) });

        DomainAssert.FailsWith(AggregateErrorCodes.AggregateStateInconsistent, () => RewardlyAccount.FromSnapshot(Guid.NewGuid(), 1, state));
    }

    [Fact]
    public void FromSnapshot_WithNegativeBalance_ShouldThrow()
    {
        var state = new RewardlyAccountSnapshotState(Guid.NewGuid(), -1, AccountStatus.Active, Array.Empty<PointsLotSnapshotState>());

        DomainAssert.FailsWith(TransactionErrorCodes.NegativePoints, () => RewardlyAccount.FromSnapshot(Guid.NewGuid(), 1, state));
    }

    [Fact]
    public void SnapshotPlusTail_ShouldEqualFullReplay_AndApplyEachTailEventOnce()
    {
        (RewardlyAccount original, List<IEvent> events) = Accounts.WithHistory(105);
        RewardlyAccount atVersion100 = RewardlyAccount.FromHistory(events.Take(100));

        RewardlyAccount fromSnapshot = RewardlyAccount.FromSnapshot(atVersion100.Id, 100, atVersion100.CreateSnapshotState());
        fromSnapshot.LoadFromHistory(events.Where(e => e.Version > 100));

        RewardlyAccount fullReplay = RewardlyAccount.FromHistory(events);
        Accounts.AssertEquivalent(fullReplay, fromSnapshot);
        Accounts.AssertEquivalent(original, fromSnapshot);
        Assert.Equal(105, fromSnapshot.Version);
        Assert.Empty(fromSnapshot.GetUncommittedEvents());
    }

    [Fact]
    public void SnapshotPlusTail_WithReappliedOldEvent_ShouldBeRejected()
    {
        (_, List<IEvent> events) = Accounts.WithHistory(12);
        RewardlyAccount at10 = RewardlyAccount.FromHistory(events.Take(10));
        RewardlyAccount restored = RewardlyAccount.FromSnapshot(at10.Id, 10, at10.CreateSnapshotState());

        Assert.Throws<InvalidOperationException>(() => restored.LoadFromHistory(events.Skip(8)));
    }

    [Fact]
    public void Snapshot_WithoutTail_ShouldReturnSnapshotState()
    {
        (RewardlyAccount original, _) = Accounts.WithHistory(30);

        RewardlyAccount restored = RewardlyAccount.FromSnapshot(original.Id, original.Version, original.CreateSnapshotState());
        restored.LoadFromHistory(Array.Empty<IEvent>());

        Accounts.AssertEquivalent(original, restored);
    }

    [Fact]
    public void RestoredAccount_ShouldKeepWorkingWithNextVersion()
    {
        (RewardlyAccount original, _) = Accounts.WithHistory(5);
        RewardlyAccount restored = RewardlyAccount.FromSnapshot(original.Id, original.Version, original.CreateSnapshotState());

        restored.CreditPoint(1, "next");

        Assert.Equal(6, Assert.Single(restored.GetUncommittedEvents()).Version);
    }
}
