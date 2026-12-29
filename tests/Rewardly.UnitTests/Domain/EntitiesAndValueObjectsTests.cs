using Rewardly.Domain.Aggregates;
using Rewardly.Domain.DomainEvents.v1;
using Rewardly.Domain.Entities;
using Rewardly.Domain.Enums;
using Rewardly.Domain.Errors;
using Rewardly.Domain.Exceptions;
using Rewardly.Domain.Exceptions.Enums;
using Rewardly.Domain.Specifications;
using Rewardly.Domain.ValueObjects;
using Rewardly.UnitTests.Support;

namespace Rewardly.UnitTests.Domain;

public class PointsLotTests
{
    private static readonly DateTime CreditedAt = new(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Constructor_WithValidData_ShouldStartWithAllPointsRemaining()
    {
        Guid id = Guid.NewGuid();

        PointsLot lot = new(id, 100, CreditedAt);

        Assert.Equal(id, lot.Id);
        Assert.Equal(100, lot.Points);
        Assert.Equal(100, lot.RemainingPoints);
        Assert.Equal(CreditedAt, lot.CreditedAt);
    }

    [Fact]
    public void ExpiresAt_ShouldBe90DaysAfterCredit()
        => Assert.Equal(CreditedAt.AddDays(90), new PointsLot(Guid.NewGuid(), 1, CreditedAt).ExpiresAt);

    [Fact]
    public void Constructor_WithEmptyId_ShouldThrow()
        => Assert.Throws<ArgumentException>(() => new PointsLot(Guid.Empty, 10, CreditedAt));

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Constructor_WithNonPositivePoints_ShouldThrowInvalidPoints(int points)
        => DomainAssert.FailsWith(TransactionErrorCodes.InvalidPoints, () => new PointsLot(Guid.NewGuid(), points, CreditedAt));

    [Fact]
    public void Consume_WithValidAmount_ShouldReduceRemainingPoints()
    {
        PointsLot lot = new(Guid.NewGuid(), 100, CreditedAt);

        lot.Consume(40);

        Assert.Equal(60, lot.RemainingPoints);
        Assert.Equal(100, lot.Points);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(101)]
    public void Consume_WithInvalidAmount_ShouldThrowAndKeepRemaining(int points)
    {
        PointsLot lot = new(Guid.NewGuid(), 100, CreditedAt);

        DomainAssert.FailsWith(TransactionErrorCodes.InsufficientPoints, () => lot.Consume(points));

        Assert.Equal(100, lot.RemainingPoints);
    }

    [Fact]
    public void Restore_ShouldPreserveAllFields()
    {
        Guid id = Guid.NewGuid();

        PointsLot lot = PointsLot.Restore(id, 100, 30, CreditedAt);

        Assert.Equal(id, lot.Id);
        Assert.Equal(100, lot.Points);
        Assert.Equal(30, lot.RemainingPoints);
        Assert.Equal(CreditedAt, lot.CreditedAt);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(101)]
    public void Restore_WithInvalidRemaining_ShouldThrowInconsistentState(int remaining)
        => DomainAssert.FailsWith(AggregateErrorCodes.AggregateStateInconsistent, () => PointsLot.Restore(Guid.NewGuid(), 100, remaining, CreditedAt));

    [Fact]
    public void Restore_WithInvalidIdOrPoints_ShouldThrow()
    {
        Assert.Throws<ArgumentException>(() => PointsLot.Restore(Guid.Empty, 100, 10, CreditedAt));
        DomainAssert.FailsWith(TransactionErrorCodes.InvalidPoints, () => PointsLot.Restore(Guid.NewGuid(), 0, 0, CreditedAt));
    }

    [Fact]
    public void Restore_WithZeroRemaining_ShouldBeAllowed()
        => Assert.Equal(0, PointsLot.Restore(Guid.NewGuid(), 10, 0, CreditedAt).RemainingPoints);
}

public class BalanceTests
{
    [Fact]
    public void Constructor_WithZeroOrPositive_ShouldStoreValue()
    {
        Assert.Equal(0, new Balance(0).Value);
        Assert.Equal(25, new Balance(25).Value);
    }

    [Fact]
    public void Constructor_WithNegative_ShouldThrowNegativePoints()
        => DomainAssert.FailsWith(TransactionErrorCodes.NegativePoints, () => new Balance(-1));

    [Fact]
    public void Add_ShouldIncreaseValue()
    {
        Balance balance = new(10);

        balance.Add(5);

        Assert.Equal(15, balance.Value);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-3)]
    public void Add_WithNonPositive_ShouldThrow(int points)
    {
        Balance balance = new(10);

        DomainAssert.FailsWith(TransactionErrorCodes.InvalidTransaction, () => balance.Add(points));

        Assert.Equal(10, balance.Value);
    }

    [Fact]
    public void Subtract_ShouldDecreaseValueAndAllowReachingZero()
    {
        Balance balance = new(10);

        balance.Subtract(10);

        Assert.Equal(0, balance.Value);
    }

    [Fact]
    public void Subtract_AboveValue_ShouldThrowInsufficientPoints()
    {
        Balance balance = new(10);

        DomainAssert.FailsWith(TransactionErrorCodes.InsufficientPoints, () => balance.Subtract(11));

        Assert.Equal(10, balance.Value);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Subtract_WithNonPositive_ShouldThrowInvalidTransaction(int points)
        => DomainAssert.FailsWith(TransactionErrorCodes.InvalidTransaction, () => new Balance(10).Subtract(points));
}

public class SpecificationTests
{
    [Fact]
    public void AccountMustBeActive_ShouldAcceptOnlyActiveAccounts()
    {
        AccountMustBeActive specification = new();

        Assert.True(specification.IsSatisfiedBy(Accounts.New()));
        Assert.False(specification.IsSatisfiedBy(Accounts.Blocked()));
        Assert.False(specification.IsSatisfiedBy(Accounts.Cancelled()));
    }

    [Theory]
    [InlineData(100, 100, true)]
    [InlineData(100, 99, true)]
    [InlineData(100, 101, false)]
    [InlineData(0, 1, false)]
    public void HasSufficientBalance_ShouldCompareBalanceWithRequestedPoints(int balance, int requested, bool expected)
    {
        RewardlyAccount account = Accounts.New();
        if (balance > 0)
            account.CreditPoint(balance, "seed");

        Assert.Equal(expected, new HasSufficientBalance(requested).IsSatisfiedBy(account));
    }
}

public class ExceptionAndEntityTests
{
    [Fact]
    public void DomainException_ShouldCarryMessageCodeAndCategory()
    {
        DomainException ex = new("boom", "CODE");

        Assert.Equal("boom", ex.Message);
        Assert.Equal("CODE", ex.ErrorCode);
        Assert.Equal(RewardlyExceptionCategory.Domain, ex.Category);
    }

    [Fact]
    public void ConcurrencyException_ShouldUseVersionConflictCode()
    {
        Guid id = Guid.NewGuid();

        ConcurrencyException ex = new(id, 3, 5);

        Assert.Equal(AggregateErrorCodes.AggregateVersionConflict, ex.ErrorCode);
        Assert.Equal(RewardlyExceptionCategory.Infrastructure, ex.Category);
        Assert.Contains(id.ToString(), ex.Message);
        Assert.Equal(AggregateErrorCodes.AggregateVersionConflict, new ConcurrencyException("x").ErrorCode);
    }

    [Fact]
    public void AggregateNotFoundException_ShouldUseNotFoundCode()
    {
        Assert.Equal(AggregateErrorCodes.AggregateNotFound, new AggregateNotFoundException().ErrorCode);
        Assert.Contains("abc", new AggregateNotFoundException("abc").Message);
        Assert.Contains(Guid.Empty.ToString(), new AggregateNotFoundException(Guid.Empty).Message);
    }

    [Fact]
    public void AccountNotFoundException_ShouldUseAccountNotFoundCode()
        => Assert.Equal(AccountErrorCodes.AccountNotFound, new AccountNotFoundException("x").ErrorCode);

    [Fact]
    public void ExpiredPointsLot_ShouldValidateArguments()
    {
        Assert.Throws<ArgumentException>(() => new ExpiredPointsLot(Guid.Empty, 10));
        DomainAssert.FailsWith(TransactionErrorCodes.InvalidPoints, () => new ExpiredPointsLot(Guid.NewGuid(), 0));
        Assert.Equal(10, new ExpiredPointsLot(Guid.NewGuid(), 10).Points);
    }

    [Fact]
    public void PointsExpired_ShouldRejectEmptyOrDuplicatedLots()
    {
        Guid lotId = Guid.NewGuid();

        Assert.Throws<ArgumentException>(() => new PointsExpired(Guid.NewGuid(), Array.Empty<ExpiredPointsLot>()));
        Assert.Throws<ArgumentException>(() => new PointsExpired(Guid.NewGuid(), new[] { new ExpiredPointsLot(lotId, 1), new ExpiredPointsLot(lotId, 2) }));
    }

    [Fact]
    public void PointsExpired_Points_ShouldSumLots()
    {
        PointsExpired expired = new(Guid.NewGuid(), new[] { new ExpiredPointsLot(Guid.NewGuid(), 3), new ExpiredPointsLot(Guid.NewGuid(), 4) });

        Assert.Equal(7, expired.Points);
    }

    [Fact]
    public void DomainEvent_ShouldStartWithGeneratedIdentityAndNoMetadata()
    {
        AccountCreated created = new(Guid.NewGuid(), Guid.NewGuid());

        Assert.NotEqual(Guid.Empty, created.EventId);
        Assert.Equal(DateTimeKind.Utc, created.OccurredAt.Kind);
        Assert.Empty(created.Metadata);
        Assert.Equal(0, created.Version);
    }

    [Fact]
    public void IdempotencyRecord_ShouldStartProcessingAndCompleteOnce()
    {
        IdempotencyRecord record = new("key", "type", "hash");

        Assert.Equal(IdempotencyStatus.Processing, record.Status);
        Assert.Null(record.Response);
        Assert.Null(record.CompletedAt);

        record.Complete("{}");

        Assert.Equal(IdempotencyStatus.Completed, record.Status);
        Assert.Equal("{}", record.Response);
        Assert.NotNull(record.CompletedAt);
        Assert.Throws<InvalidOperationException>(() => record.Complete("again"));
    }

    [Theory]
    [InlineData("", "type", "hash")]
    [InlineData("key", " ", "hash")]
    [InlineData("key", "type", "")]
    public void IdempotencyRecord_WithBlankArguments_ShouldThrow(string key, string type, string hash)
        => Assert.Throws<ArgumentException>(() => new IdempotencyRecord(key, type, hash));

    [Fact]
    public void IdempotencyRecord_Restore_ShouldValidateStatusConsistency()
    {
        DateTime now = DateTime.UtcNow;

        Assert.Throws<ArgumentException>(() => IdempotencyRecord.Restore("k", "t", "h", IdempotencyStatus.Completed, null, now, null));
        Assert.Throws<ArgumentException>(() => IdempotencyRecord.Restore("k", "t", "h", IdempotencyStatus.Processing, "resp", now, null));

        IdempotencyRecord completed = IdempotencyRecord.Restore("k", "t", "h", IdempotencyStatus.Completed, "r", now, now);
        Assert.Equal("r", completed.Response);
    }

    [Fact]
    public void Snapshot_ShouldValidateArguments()
    {
        var state = Accounts.New().CreateSnapshotState();

        Assert.Throws<ArgumentException>(() => new Snapshot(Guid.Empty, "T", 1, state, DateTime.UtcNow));
        Assert.Throws<ArgumentException>(() => new Snapshot(Guid.NewGuid(), " ", 1, state, DateTime.UtcNow));
        Assert.Throws<ArgumentOutOfRangeException>(() => new Snapshot(Guid.NewGuid(), "T", 0, state, DateTime.UtcNow));
        Assert.Throws<ArgumentNullException>(() => new Snapshot(Guid.NewGuid(), "T", 1, null!, DateTime.UtcNow));
    }

    [Fact]
    public void RewardlyException_WithInnerException_ShouldPreserveIt()
    {
        InvalidOperationException inner = new("inner");

        var ex = new TestRewardlyException("outer", "C", inner);

        Assert.Same(inner, ex.InnerException);
        Assert.Equal("C", ex.ErrorCode);
    }

    private sealed class TestRewardlyException : RewardlyException
    {
        public TestRewardlyException(string message, string code, Exception inner)
            : base(message, code, RewardlyExceptionCategory.Security, inner) { }
    }
}
