using Rewardly.Domain.Aggregates;
using Rewardly.Domain.DomainEvents.v1;
using Rewardly.Domain.Enums;
using Rewardly.Domain.Errors;
using Rewardly.UnitTests.Support;

namespace Rewardly.UnitTests.Domain;

public class RewardlyAccountTests
{
    #region Create

    [Fact]
    public void Create_ShouldRaiseAccountCreatedAndStartActiveWithZeroBalance()
    {
        Guid id = Guid.NewGuid();
        Guid userId = Guid.NewGuid();

        RewardlyAccount account = RewardlyAccount.Create(id, userId);

        AccountCreated created = Assert.IsType<AccountCreated>(Assert.Single(account.GetUncommittedEvents()));
        Assert.Equal(id, created.AggregateId);
        Assert.Equal(userId, created.UserId);
        Assert.Equal(1, created.Version);
        Assert.Equal(id, account.Id);
        Assert.Equal(userId, account.UserId);
        Assert.Equal(1, account.Version);
        Assert.Equal(0, account.Balance.Value);
        Assert.Equal(AccountStatus.Active, account.Status);
        Assert.Empty(account.PointsLots);
    }

    #endregion

    #region Credit

    [Fact]
    public void CreditPoint_OnActiveAccount_ShouldRaiseEventUpdateBalanceAndCreateLot()
    {
        RewardlyAccount account = Accounts.New();

        account.CreditPoint(100, "welcome");

        PointsCredited credited = Assert.IsType<PointsCredited>(account.GetUncommittedEvents().Last());
        Assert.Equal(100, credited.Points);
        Assert.Equal("welcome", credited.Reason);
        Assert.Equal(2, account.Version);
        Assert.Equal(100, account.Balance.Value);

        var lot = Assert.Single(account.PointsLots);
        Assert.Equal(credited.EventId, lot.Id);
        Assert.Equal(credited.OccurredAt, lot.CreditedAt);
        Assert.Equal(100, lot.Points);
        Assert.Equal(100, lot.RemainingPoints);
    }

    [Fact]
    public void CreditPoint_WithNullReason_ShouldUseDefaultReason()
    {
        RewardlyAccount account = Accounts.New();

        account.CreditPoint(10, null);

        Assert.Equal("No reason", Assert.IsType<PointsCredited>(account.GetUncommittedEvents().Last()).Reason);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(-100)]
    public void CreditPoint_WithInvalidPoints_ShouldThrowInvalidPointsAndKeepState(int points)
    {
        RewardlyAccount account = Accounts.WithBalance(50);

        DomainAssert.FailsWith(TransactionErrorCodes.InvalidPoints, () => account.CreditPoint(points, "x"));

        DomainAssert.AssertUnchanged(account, version: 2, balance: 50, events: 2, lots: 1);
    }

    [Theory]
    [InlineData(AccountStatus.Blocked)]
    [InlineData(AccountStatus.Cancelled)]
    public void CreditPoint_OnInactiveAccount_ShouldThrowAccountInactive(AccountStatus status)
    {
        RewardlyAccount account = status == AccountStatus.Blocked ? Accounts.Blocked() : Accounts.Cancelled();
        int version = account.Version;
        int events = account.GetUncommittedEvents().Count;

        DomainAssert.FailsWith(AccountErrorCodes.AccountInactive, () => account.CreditPoint(10, "x"));

        DomainAssert.AssertUnchanged(account, version, 0, events, 0);
    }

    #endregion

    #region Debit

    [Fact]
    public void DebitPoints_WithSufficientBalance_ShouldRaiseEventAndReduceBalance()
    {
        RewardlyAccount account = Accounts.WithBalance(100);

        account.DebitPoints(30, "purchase");

        PointsDebited debited = Assert.IsType<PointsDebited>(account.GetUncommittedEvents().Last());
        Assert.Equal(30, debited.Points);
        Assert.Equal("purchase", debited.Reason);
        Assert.Equal(70, account.Balance.Value);
        Assert.Equal(70, account.PointsLots.Sum(l => l.RemainingPoints));
        Assert.Equal(3, account.Version);
    }

    [Fact]
    public void DebitPoints_ExactBalance_ShouldLeaveBalanceAtZero()
    {
        RewardlyAccount account = Accounts.WithBalance(100);

        account.DebitPoints(100, "all");

        Assert.Equal(0, account.Balance.Value);
        Assert.All(account.PointsLots, l => Assert.Equal(0, l.RemainingPoints));
    }

    [Fact]
    public void DebitPoints_AboveBalance_ShouldThrowInsufficientPointsAndKeepState()
    {
        RewardlyAccount account = Accounts.WithBalance(100);

        DomainAssert.FailsWith(TransactionErrorCodes.InsufficientPoints, () => account.DebitPoints(101, "x"));

        DomainAssert.AssertUnchanged(account, version: 2, balance: 100, events: 2, lots: 1);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    public void DebitPoints_WithInvalidPoints_ShouldThrowInvalidPoints(int points)
    {
        RewardlyAccount account = Accounts.WithBalance(100);

        DomainAssert.FailsWith(TransactionErrorCodes.InvalidPoints, () => account.DebitPoints(points, "x"));

        DomainAssert.AssertUnchanged(account, version: 2, balance: 100, events: 2, lots: 1);
    }

    [Theory]
    [InlineData(AccountStatus.Blocked)]
    [InlineData(AccountStatus.Cancelled)]
    public void DebitPoints_OnInactiveAccount_ShouldThrowAccountInactive(AccountStatus status)
    {
        RewardlyAccount account = Accounts.FromLots(status, (100, 100, 1));

        DomainAssert.FailsWith(AccountErrorCodes.AccountInactive, () => account.DebitPoints(10, "x"));

        Assert.Equal(100, account.Balance.Value);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void DebitPoints_WithoutReason_ShouldThrowInvalidRequestAndKeepState(string reason)
    {
        RewardlyAccount account = Accounts.WithBalance(100);

        DomainAssert.FailsWith(ValidationErrorCodes.InvalidRequest, () => account.DebitPoints(10, reason));

        DomainAssert.AssertUnchanged(account, version: 2, balance: 100, events: 2, lots: 1);
    }

    #endregion

    #region Redeem

    [Fact]
    public void RewardRedeem_WithSufficientBalance_ShouldRaiseEventAndReduceBalance()
    {
        RewardlyAccount account = Accounts.WithBalance(500);
        Guid rewardId = Guid.NewGuid();

        account.RewardRedeem(rewardId, 200);

        RewardRedeemed redeemed = Assert.IsType<RewardRedeemed>(account.GetUncommittedEvents().Last());
        Assert.Equal(rewardId, redeemed.RewardId);
        Assert.Equal(200, redeemed.Points);
        Assert.Equal(300, account.Balance.Value);
        Assert.Equal(300, account.PointsLots.Sum(l => l.RemainingPoints));
    }

    [Fact]
    public void RewardRedeem_WithInsufficientBalance_ShouldThrow()
    {
        RewardlyAccount account = Accounts.WithBalance(100);

        DomainAssert.FailsWith(TransactionErrorCodes.InsufficientPoints, () => account.RewardRedeem(Guid.NewGuid(), 101));

        DomainAssert.AssertUnchanged(account, version: 2, balance: 100, events: 2, lots: 1);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-10)]
    public void RewardRedeem_WithInvalidPoints_ShouldThrowInvalidPoints(int points)
    {
        RewardlyAccount account = Accounts.WithBalance(100);

        DomainAssert.FailsWith(TransactionErrorCodes.InvalidPoints, () => account.RewardRedeem(Guid.NewGuid(), points));
    }

    [Fact]
    public void RewardRedeem_OnBlockedAccount_ShouldThrowAccountInactive()
    {
        RewardlyAccount account = Accounts.WithBalance(100);
        account.Block("fraud");

        DomainAssert.FailsWith(AccountErrorCodes.AccountInactive, () => account.RewardRedeem(Guid.NewGuid(), 10));
    }

    #endregion

    #region FIFO

    [Fact]
    public void Debit_ShouldConsumeOldestLotsFirst()
    {
        RewardlyAccount account = Accounts.New();
        account.CreditPoint(100, "A");
        account.CreditPoint(200, "B");
        account.CreditPoint(300, "C");

        account.DebitPoints(150, "debit");

        int[] remaining = account.PointsLots.Select(l => l.RemainingPoints).ToArray();
        Assert.Equal(new[] { 0, 150, 300 }, remaining);
        Assert.Equal(450, account.Balance.Value);
    }

    [Fact]
    public void Debit_ShouldSpanMultipleLotsAndSkipExhaustedOnes()
    {
        RewardlyAccount account = Accounts.New();
        account.CreditPoint(100, "A");
        account.CreditPoint(200, "B");
        account.CreditPoint(300, "C");

        account.DebitPoints(250, "first");
        account.DebitPoints(100, "second");

        Assert.Equal(new[] { 0, 0, 250 }, account.PointsLots.Select(l => l.RemainingPoints).ToArray());
        Assert.Equal(250, account.Balance.Value);
        Assert.All(account.PointsLots, l => Assert.InRange(l.RemainingPoints, 0, l.Points));
    }

    [Fact]
    public void Redeem_ShouldAlsoFollowFifo()
    {
        RewardlyAccount account = Accounts.New();
        account.CreditPoint(100, "A");
        account.CreditPoint(100, "B");

        account.RewardRedeem(Guid.NewGuid(), 120);

        Assert.Equal(new[] { 0, 80 }, account.PointsLots.Select(l => l.RemainingPoints).ToArray());
    }

    [Fact]
    public void Debit_ShouldPreserveLotOrder()
    {
        RewardlyAccount account = Accounts.New();
        account.CreditPoint(10, "A");
        account.CreditPoint(20, "B");
        Guid[] ids = account.PointsLots.Select(l => l.Id).ToArray();

        account.DebitPoints(15, "x");

        Assert.Equal(ids, account.PointsLots.Select(l => l.Id).ToArray());
    }

    #endregion

    #region Expiration

    [Fact]
    public void ExpirePoints_WithoutLots_ShouldNotRaiseEvents()
    {
        RewardlyAccount account = Accounts.New();
        int events = account.GetUncommittedEvents().Count;

        account.ExpirePoints();

        Assert.Equal(events, account.GetUncommittedEvents().Count);
    }

    [Fact]
    public void ExpirePoints_WhenLotsAreYoungerThan90Days_ShouldNotExpire()
    {
        RewardlyAccount account = Accounts.FromLots(AccountStatus.Active, (100, 100, 89.9), (50, 50, 1));

        account.ExpirePoints();

        Assert.Empty(account.GetUncommittedEvents());
        Assert.Equal(150, account.Balance.Value);
    }

    [Fact]
    public void ExpirePoints_JustPast90Days_ShouldExpireRemainingPoints()
    {
        RewardlyAccount account = Accounts.FromLots(AccountStatus.Active, (100, 100, 90.01));

        account.ExpirePoints();

        PointsExpired expired = Assert.IsType<PointsExpired>(Assert.Single(account.GetUncommittedEvents()));
        Assert.Equal(100, expired.Points);
        Assert.Equal(0, account.Balance.Value);
        Assert.Equal(0, account.PointsLots.Single().RemainingPoints);
    }

    [Fact]
    public void ExpirePoints_ShouldOnlyExpireRemainingPointsOfEligibleLots()
    {
        RewardlyAccount account = Accounts.FromLots(
            AccountStatus.Active,
            (100, 40, 120),   // parcialmente consumido e expirado
            (50, 0, 100),     // totalmente consumido: ignorado
            (30, 30, 10),     // ainda válido
            (20, 20, 95));    // expirado

        account.ExpirePoints();

        PointsExpired expired = Assert.IsType<PointsExpired>(Assert.Single(account.GetUncommittedEvents()));
        Assert.Equal(2, expired.ExpiredLots.Count);
        Assert.Equal(60, expired.Points);
        Assert.Equal(30, account.Balance.Value);
        Assert.Equal(new[] { 0, 0, 30, 0 }, account.PointsLots.Select(l => l.RemainingPoints).ToArray());
    }

    [Fact]
    public void ExpirePoints_ExecutedTwice_ShouldNotExpireSamePointsAgain()
    {
        RewardlyAccount account = Accounts.FromLots(AccountStatus.Active, (100, 100, 100));

        account.ExpirePoints();
        account.ExpirePoints();

        Assert.Single(account.GetUncommittedEvents());
        Assert.Equal(0, account.Balance.Value);
    }

    [Fact]
    public void Apply_PointsExpired_ForUnknownLot_ShouldFailAsInconsistentState()
    {
        RewardlyAccount account = Accounts.FromLots(AccountStatus.Active, (100, 100, 100));
        var unknown = new PointsExpired(account.Id, new[] { new Rewardly.Domain.Entities.ExpiredPointsLot(Guid.NewGuid(), 10) }).WithVersion(2);

        DomainAssert.FailsWith(AggregateErrorCodes.AggregateStateInconsistent, () => account.LoadFromHistory(new[] { unknown }));
    }

    [Fact]
    public void Apply_PointsExpired_AboveLotRemaining_ShouldFailAsInconsistentState()
    {
        RewardlyAccount account = Accounts.FromLots(AccountStatus.Active, (100, 50, 100));
        Guid lotId = account.PointsLots.Single().Id;
        var tooMuch = new PointsExpired(account.Id, new[] { new Rewardly.Domain.Entities.ExpiredPointsLot(lotId, 60) }).WithVersion(2);

        DomainAssert.FailsWith(AggregateErrorCodes.AggregateStateInconsistent, () => account.LoadFromHistory(new[] { tooMuch }));
        Assert.Equal(50, account.PointsLots.Single().RemainingPoints);
    }

    [Fact]
    public void Apply_PointsExpired_AboveBalance_ShouldFailAsInconsistentState()
    {
        // Lote com 100 restantes mas saldo 40: estado já inconsistente vindo do snapshot
        var state = new Rewardly.Domain.Snapshots.RewardlyAccountSnapshotState(
            Guid.NewGuid(), 40, AccountStatus.Active,
            new[] { new Rewardly.Domain.Snapshots.PointsLotSnapshotState(Guid.NewGuid(), 100, 100, DateTime.UtcNow.AddDays(-100)) });
        RewardlyAccount account = RewardlyAccount.FromSnapshot(Guid.NewGuid(), 1, state);
        Guid lotId = account.PointsLots.Single().Id;
        var expired = new PointsExpired(account.Id, new[] { new Rewardly.Domain.Entities.ExpiredPointsLot(lotId, 100) }).WithVersion(2);

        DomainAssert.FailsWith(AggregateErrorCodes.AggregateStateInconsistent, () => account.LoadFromHistory(new[] { expired }));
    }

    #endregion

    #region Block / Cancel

    [Fact]
    public void Block_OnActiveAccount_ShouldRaiseEventAndChangeStatus()
    {
        RewardlyAccount account = Accounts.New();

        account.Block("fraud");

        AccountBlocked blocked = Assert.IsType<AccountBlocked>(account.GetUncommittedEvents().Last());
        Assert.Equal("fraud", blocked.Reason);
        Assert.Equal(AccountStatus.Blocked, account.Status);
        Assert.Equal(2, account.Version);
    }

    [Fact]
    public void Block_WhenAlreadyBlocked_ShouldBeNoOp()
    {
        RewardlyAccount account = Accounts.Blocked();

        account.Block("again");

        Assert.Equal(2, account.Version);
        Assert.Single(account.GetUncommittedEvents().OfType<AccountBlocked>());
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public void Block_WithoutReason_ShouldThrowInvalidRequest(string reason)
    {
        RewardlyAccount account = Accounts.New();

        DomainAssert.FailsWith(ValidationErrorCodes.InvalidRequest, () => account.Block(reason));

        Assert.Equal(AccountStatus.Active, account.Status);
    }

    /// <summary>
    /// Documenta o comportamento atual: o domínio não impede bloquear uma conta cancelada
    /// (o status "Cancelled" é sobrescrito por "Blocked").
    /// </summary>
    [Fact]
    public void Block_OnCancelledAccount_CurrentBehavior_OverwritesStatus()
    {
        RewardlyAccount account = Accounts.Cancelled();

        account.Block("fraud");

        Assert.Equal(AccountStatus.Blocked, account.Status);
    }

    [Fact]
    public void Cancel_WithZeroBalance_ShouldRaiseEventAndChangeStatus()
    {
        RewardlyAccount account = Accounts.New();

        account.Cancel("closing");

        AccountCancelled cancelled = Assert.IsType<AccountCancelled>(account.GetUncommittedEvents().Last());
        Assert.Equal("closing", cancelled.Reason);
        Assert.Equal(AccountStatus.Cancelled, account.Status);
    }

    [Fact]
    public void Cancel_WithNullReason_ShouldUseDefaultReason()
    {
        RewardlyAccount account = Accounts.New();

        account.Cancel(null);

        Assert.Equal("No reason", Assert.IsType<AccountCancelled>(account.GetUncommittedEvents().Last()).Reason);
    }

    [Fact]
    public void Cancel_WithPositiveBalance_ShouldThrowAndKeepStatus()
    {
        RewardlyAccount account = Accounts.WithBalance(10);

        DomainAssert.FailsWith(AccountErrorCodes.AccountHasRemainingPoints, () => account.Cancel("x"));

        Assert.Equal(AccountStatus.Active, account.Status);
        Assert.Equal(2, account.Version);
    }

    [Fact]
    public void Cancel_WhenAlreadyCancelled_ShouldBeNoOp()
    {
        RewardlyAccount account = Accounts.Cancelled();

        account.Cancel("again");

        Assert.Single(account.GetUncommittedEvents().OfType<AccountCancelled>());
        Assert.Equal(2, account.Version);
    }

    [Fact]
    public void Cancel_BlockedAccountWithZeroBalance_ShouldCancel()
    {
        RewardlyAccount account = Accounts.Blocked();

        account.Cancel("closing");

        Assert.Equal(AccountStatus.Cancelled, account.Status);
    }

    [Fact]
    public void CancelledAccount_AfterAllPointsDebited_ShouldBeAllowed()
    {
        RewardlyAccount account = Accounts.WithBalance(10);
        account.DebitPoints(10, "all");

        account.Cancel("closing");

        Assert.Equal(AccountStatus.Cancelled, account.Status);
    }

    #endregion
}
