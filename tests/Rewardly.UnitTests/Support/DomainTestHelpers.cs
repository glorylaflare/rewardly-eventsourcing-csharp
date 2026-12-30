using Rewardly.Domain.Aggregates;
using Rewardly.Domain.DomainEvents.v1;
using Rewardly.Domain.Enums;
using Rewardly.Domain.Exceptions;
using Rewardly.Domain.Interfaces.v1;
using Rewardly.Domain.Snapshots;
using System.Reflection;

namespace Rewardly.UnitTests.Support;

internal static class Accounts
{
    public static RewardlyAccount New(Guid? id = null, Guid? userId = null)
        => RewardlyAccount.Create(id ?? Guid.NewGuid(), userId ?? Guid.NewGuid());

    public static RewardlyAccount WithBalance(int points)
    {
        RewardlyAccount account = New();
        account.CreditPoint(points, "seed");
        return account;
    }

    /// <summary>
    /// Restaura uma conta (versão 1) com lotes de idade controlada. A expiração depende do relógio
    /// do sistema; por isso os lotes são descritos como "dias atrás".
    /// </summary>
    public static RewardlyAccount FromLots(AccountStatus status, params (int Points, int Remaining, double DaysAgo)[] lots)
    {
        PointsLotSnapshotState[] lotStates = lots
            .Select(l => new PointsLotSnapshotState(Guid.NewGuid(), l.Points, l.Remaining, DateTime.UtcNow.AddDays(-l.DaysAgo)))
            .ToArray();

        RewardlyAccountSnapshotState state = new(Guid.NewGuid(), lotStates.Sum(l => l.RemainingPoints), status, lotStates);

        return RewardlyAccount.FromSnapshot(Guid.NewGuid(), 1, state);
    }

    public static RewardlyAccount Blocked()
    {
        RewardlyAccount account = New();
        account.Block("fraud");
        return account;
    }

    public static RewardlyAccount Cancelled()
    {
        RewardlyAccount account = New();
        account.Cancel("closed");
        return account;
    }

    /// <summary>Gera um histórico ordenado com <paramref name="count"/> eventos (criação + movimentações).</summary>
    public static (RewardlyAccount Account, List<IEvent> Events) WithHistory(int count)
    {
        RewardlyAccount account = New();

        for (int i = 1; i < count; i++)
        {
            if (i % 3 == 0)
                account.DebitPoints(1, "debit");
            else
                account.CreditPoint(5, "credit");
        }

        return (account, account.GetUncommittedEvents().ToList());
    }

    public static void AssertEquivalent(RewardlyAccount expected, RewardlyAccount actual)
    {
        Assert.Equal(expected.Id, actual.Id);
        Assert.Equal(expected.UserId, actual.UserId);
        Assert.Equal(expected.Version, actual.Version);
        Assert.Equal(expected.Balance.Value, actual.Balance.Value);
        Assert.Equal(expected.Status, actual.Status);
        Assert.Equal(expected.PointsLots.Count, actual.PointsLots.Count);

        foreach ((var e, var a) in expected.PointsLots.Zip(actual.PointsLots))
        {
            Assert.Equal(e.Id, a.Id);
            Assert.Equal(e.Points, a.Points);
            Assert.Equal(e.RemainingPoints, a.RemainingPoints);
            Assert.Equal(e.CreditedAt, a.CreditedAt);
        }
    }
}

internal static class EventVersioning
{
    /// <summary>Atribui a versão de um evento fabricado manualmente (o setter é interno ao Domain).</summary>
    public static T WithVersion<T>(this T @event, int version) where T : DomainEvent
    {
        typeof(DomainEvent)
            .GetMethod("SetVersion", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(@event, new object[] { version });

        return @event;
    }
}

internal static class DomainAssert
{
    /// <summary>Valida a exceção de negócio, desembrulhando falhas ocorridas dentro de Apply (invocado por reflection).</summary>
    public static RewardlyException Fails(Action action)
    {
        Exception ex = Assert.ThrowsAny<Exception>(action);

        if (ex is TargetInvocationException { InnerException: not null } wrapped)
            ex = wrapped.InnerException!;

        return Assert.IsAssignableFrom<RewardlyException>(ex);
    }

    public static void FailsWith(string errorCode, Action action)
        => Assert.Equal(errorCode, Fails(action).ErrorCode);

    public static void AssertUnchanged(RewardlyAccount account, int version, int balance, int events, int lots)
    {
        Assert.Equal(version, account.Version);
        Assert.Equal(balance, account.Balance.Value);
        Assert.Equal(events, account.GetUncommittedEvents().Count);
        Assert.Equal(lots, account.PointsLots.Count);
    }
}
