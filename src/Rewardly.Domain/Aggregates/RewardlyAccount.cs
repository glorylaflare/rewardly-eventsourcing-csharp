using Rewardly.Domain.Abstractions;
using Rewardly.Domain.DomainEvents.v1;
using Rewardly.Domain.Entities;
using Rewardly.Domain.Enums;
using Rewardly.Domain.Interfaces.v1;
using Rewardly.Domain.Snapshots;
using Rewardly.Domain.Specifications;
using Rewardly.Domain.ValueObjects;

namespace Rewardly.Domain.Aggregates;

public sealed class RewardlyAccount : AggregateRoot
{
    private readonly List<PointsLot> _pointsLots = new();

    public Guid UserId { get; private set; }
    public Balance Balance { get; private set; } = null!;
    public AccountStatus Status { get; private set; }
    
    public IReadOnlyCollection<PointsLot> PointsLots => _pointsLots;

    private RewardlyAccount() { }

    public static RewardlyAccount Create(Guid aggregateId, Guid userId)
    {
        RewardlyAccount? account = new RewardlyAccount();
        account.RaiseEvent(new AccountCreated(aggregateId, userId));
        return account;
    }

    public static RewardlyAccount FromHistory(IEnumerable<IEvent> events)
    {
        List<IEvent>? history = events.ToList();

        if (history.Count == 0)
        {
            throw new InvalidOperationException("History cannot be empty.");
        }

        RewardlyAccount? account = new RewardlyAccount();
        account.LoadFromHistory(events);
        return account;
    }

    public static RewardlyAccount FromSnapshot(Guid aggregateId, int version, RewardlyAccountSnapshotState state)
    {
        ArgumentNullException.ThrowIfNull(state);

        if (aggregateId == Guid.Empty)
            throw new ArgumentException("AggregateId cannot be empty.", nameof(aggregateId));

        if (version <= 0)
            throw new ArgumentOutOfRangeException(nameof(version));


        RewardlyAccount account = new RewardlyAccount
        {
            Id = aggregateId,
            UserId = state.UserId,
            Balance = new Balance(state.Balance),
            Status = state.Status
        };

        foreach (PointsLotSnapshotState lot in state.PointsLots)
        {
            account._pointsLots.Add(
                PointsLot.Restore(lot.Id, lot.Points, lot.RemainingPoints, lot.CreditedAt));
        }

        account.RestoreVersion(version);

        return account;
    }

    public RewardlyAccountSnapshotState CreateSnapshotState()
        => new RewardlyAccountSnapshotState(
            UserId,
            Balance.Value,
            Status,
            _pointsLots.Select(p => new PointsLotSnapshotState(
                p.Id,
                p.Points,
                p.RemainingPoints,
                p.CreditedAt))
            .ToList());


    public void CreditPoint(int points, string? reason)
    {
        EnsureActive();
        ValidatePoints(points);
        RaiseEvent(new PointsCredited(Id, points, reason));
    }

    public void DebitPoints(int points, string reason)
    {
        EnsureActive();
        ValidatePoints(points);
        EnsureSufficientBalance(points);
        RaiseEvent(new PointsDebited(Id, points, reason));
    }

    public void RewardRedeem(Guid rewardId, int points)
    {
        EnsureActive();
        ValidatePoints(points);
        EnsureSufficientBalance(points);
        RaiseEvent(new RewardRedeemed(Id, rewardId, points));
    }

    public void ExpirePoints()
    {
        var now = DateTime.UtcNow;

        List<ExpiredPointsLot>? expiredLots = _pointsLots
            .Where(lot => lot.ExpiresAt <= now && lot.RemainingPoints > 0)
            .Select(lot => new ExpiredPointsLot(
                lot.Id,
                lot.RemainingPoints))
            .ToList();

        if (expiredLots.Count == 0)
            return;

        RaiseEvent(new PointsExpired(Id, expiredLots));
    }

    public void Block(string reason)
    {
        if (Status == AccountStatus.Blocked)
            return;

        RaiseEvent(new AccountBlocked(Id, reason));
    }

    public void Cancel(string? reason)
    {
        if (Status == AccountStatus.Cancelled)
            return;

        if (Balance.Value > 0)
            throw new DomainException("You can't cancel an account with remaining points", AccountErrorCodes.AccountHasRemainingPoints);

        RaiseEvent(new AccountCancelled(Id, reason));
    }

    #region APPLY METHODS USING BY REFLECTION ON APPLYEVENT() METHOD
    private void Apply(AccountCreated @event)
    {
        Id = @event.AggregateId;
        UserId = @event.UserId;
        Balance = new Balance(0);
        Status = AccountStatus.Active;
    }

    private void Apply(PointsCredited @event)
    {
        Balance.Add(@event.Points);
        _pointsLots.Add(new PointsLot(@event.EventId, @event.Points, @event.OccurredAt));
    }

    private void Apply(PointsDebited @event)
    {
        Balance.Subtract(@event.Points);
        ConsumePointsFromLots(@event.Points);
    }

    private void Apply(PointsExpired @event)
    {
        List<ExpiredPointsLot>? expiredLots = @event.ExpiredLots.ToList();

        foreach (ExpiredPointsLot expiredLot in expiredLots)
        {
            PointsLot? lot = _pointsLots.SingleOrDefault(p => p.Id == expiredLot.LotId);

            if (lot is null || expiredLot.Points > lot.RemainingPoints)
                throw new DomainException("Aggregate state is inconsistent.", AggregateErrorCodes.AggregateStateInconsistent);
        }

        int totalPoints = @event.Points;

        if (totalPoints > Balance.Value)
            throw new DomainException("Aggregate state is inconsistent.", AggregateErrorCodes.AggregateStateInconsistent);

        foreach (ExpiredPointsLot expiredLot in expiredLots)
        {
            PointsLot? lot = _pointsLots.Single(p => p.Id == expiredLot.LotId);
            lot.Consume(expiredLot.Points);
        }

        Balance.Subtract(totalPoints);
    }

    private void Apply(RewardRedeemed @event)
    {
        Balance.Subtract(@event.Points);
        ConsumePointsFromLots(@event.Points);
    }

    private void Apply(AccountBlocked @event)
    {
        Status = AccountStatus.Blocked;
    }

    private void Apply(AccountCancelled @event)
    {
        Status = AccountStatus.Cancelled;
    }
    #endregion

    private void EnsureActive()
    {
        if (!new AccountMustBeActive().IsSatisfiedBy(this))
            throw new DomainException("Account is not active", AccountErrorCodes.AccountInactive);
    }

    private void ValidatePoints(int points)
    {
        if (points <= 0)
            throw new DomainException("Invalid points", TransactionErrorCodes.InvalidPoints);
    }

    private void EnsureSufficientBalance(int points)
    {
        if (!new HasSufficientBalance(points).IsSatisfiedBy(this))
            throw new DomainException("Insufficient balance", TransactionErrorCodes.InsufficientPoints);
    }

    private void ConsumePointsFromLots(int points)
    {
        int remainingToConsume = points;

        foreach(PointsLot lot in _pointsLots)
        {
            if (remainingToConsume == 0)
                break;

            if (lot.RemainingPoints == 0)
                continue;

            int amountToConsume = Math.Min(remainingToConsume, lot.RemainingPoints);
            lot.Consume(amountToConsume);

            remainingToConsume -= amountToConsume;
        }

        if (remainingToConsume > 0)
            throw new DomainException("Aggregate state is inconsistent", AggregateErrorCodes.AggregateStateInconsistent);
    }
}
