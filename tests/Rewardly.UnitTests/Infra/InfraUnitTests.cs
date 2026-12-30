using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Rewardly.Application.Interfaces.Services.v1;
using Rewardly.Domain.DomainEvents.v1;
using Rewardly.Domain.Entities;
using Rewardly.Domain.Enums;
using Rewardly.Domain.Exceptions;
using Rewardly.Domain.Interfaces.v1;
using Rewardly.Infra.BackgroundServices;
using Rewardly.Infra.Mapper;
using Rewardly.UnitTests.Support;

namespace Rewardly.UnitTests.Infra;

public class EventMapperTests
{
    private static IEnumerable<IEvent> AllEventKinds()
    {
        Guid id = Guid.NewGuid();
        var account = Accounts.New(id);
        account.CreditPoint(100, "credit");
        account.DebitPoints(10, "debit");
        account.RewardRedeem(Guid.NewGuid(), 5);
        foreach (IEvent e in account.GetUncommittedEvents())
            yield return e;

        var expiring = Accounts.FromLots(AccountStatus.Active, (50, 50, 100));
        expiring.ExpirePoints();
        yield return expiring.GetUncommittedEvents().Single();

        var blocked = Accounts.New();
        blocked.Block("fraud");
        yield return blocked.GetUncommittedEvents().Last();

        var cancelled = Accounts.New();
        cancelled.Cancel("bye");
        yield return cancelled.GetUncommittedEvents().Last();
    }

    [Fact]
    public void ToDocument_ThenToDomainEvent_ShouldRoundTripEveryEventType()
    {
        foreach (IEvent original in AllEventKinds())
        {
            var document = EventMapper.ToDocument(original);
            IEvent restored = EventMapper.ToDomainEvent(document);

            Assert.Equal(original.GetType(), restored.GetType());
            Assert.Equal(original.EventId, restored.EventId);
            Assert.Equal(original.AggregateId, restored.AggregateId);
            Assert.Equal(original.Version, restored.Version);
            Assert.Equal(original.OccurredAt, restored.OccurredAt);
            Assert.Equal(original.GetType().Name, document.EventType);
        }
    }

    [Fact]
    public void RoundTrip_ShouldPreserveEventSpecificPayload()
    {
        var expiring = Accounts.FromLots(AccountStatus.Active, (50, 30, 100), (20, 20, 99));
        expiring.ExpirePoints();
        PointsExpired original = Assert.IsType<PointsExpired>(expiring.GetUncommittedEvents().Single());

        PointsExpired restored = Assert.IsType<PointsExpired>(EventMapper.ToDomainEvent(EventMapper.ToDocument(original)));

        Assert.Equal(50, restored.Points);
        Assert.Equal(original.ExpiredLots.Select(l => (l.LotId, l.Points)), restored.ExpiredLots.Select(l => (l.LotId, l.Points)));
    }

    [Fact]
    public void ToDomainEvent_ForUnknownType_ShouldThrowInvalidEventType()
    {
        var document = EventMapper.ToDocument(new AccountCreated(Guid.NewGuid(), Guid.NewGuid()));
        var unknown = new Rewardly.Infra.Persistence.EventDocument(
            document.EventId, "Unknown", document.Payload, 1, document.OccurredAt, document.AggregateId, document.Metadata);

        Assert.Throws<InvalidEventTypeException>(() => EventMapper.ToDomainEvent(unknown));
    }

    [Fact]
    public void EventTypeRegistry_ShouldResolveAllDomainEvents()
    {
        foreach (Type type in new[] { typeof(AccountCreated), typeof(AccountBlocked), typeof(AccountCancelled), typeof(PointsCredited), typeof(PointsDebited), typeof(PointsExpired), typeof(RewardRedeemed) })
            Assert.Equal(type, EventTypeRegistry.GetEventType(type.Name));

        Assert.Throws<InvalidEventTypeException>(() => EventTypeRegistry.GetEventType("DomainEvent"));
    }

    [Fact]
    public void IdempotencyMapper_ShouldRoundTripRecords()
    {
        var processing = new IdempotencyRecord("k", "t", "h");
        var completed = new IdempotencyRecord("k2", "t", "h");
        completed.Complete("{\"a\":1}");

        foreach (IdempotencyRecord record in new[] { processing, completed })
        {
            IdempotencyRecord restored = IdempotencyMapper.ToDomain(IdempotencyMapper.ToDocument(record));

            Assert.Equal(record.IdempotencyKey, restored.IdempotencyKey);
            Assert.Equal(record.CommandType, restored.CommandType);
            Assert.Equal(record.RequestHash, restored.RequestHash);
            Assert.Equal(record.Status, restored.Status);
            Assert.Equal(record.Response, restored.Response);
            Assert.Equal(record.CompletedAt, restored.CompletedAt);
        }
    }
}

public class PointsExpirationBackgroundServiceTests
{
    private readonly IEventStore _eventStore = Substitute.For<IEventStore>();
    private readonly IRewardlyAccountService _accountService = Substitute.For<IRewardlyAccountService>();
    private readonly ServiceProvider _provider;
    private readonly PointsExpirationBackgroundService _service;

    public PointsExpirationBackgroundServiceTests()
    {
        ServiceCollection services = new();
        services.AddScoped(_ => _eventStore);
        services.AddScoped(_ => _accountService);
        _provider = services.BuildServiceProvider();
        _service = new PointsExpirationBackgroundService(_provider.GetRequiredService<IServiceScopeFactory>(), NullLogger<PointsExpirationBackgroundService>.Instance);
    }

    private static Guid[] Ids(int count) => Enumerable.Range(0, count).Select(_ => Guid.NewGuid()).ToArray();

    private async Task RunFirstCycleAsync(Func<bool> done)
    {
        await _service.StartAsync(CancellationToken.None);
        for (int i = 0; i < 200 && !done(); i++)
            await Task.Delay(25);
        await _service.StopAsync(CancellationToken.None);
    }

    [Fact]
    public async Task FirstCycle_ShouldUse90DayCutoffAndExpireEachReturnedAccount()
    {
        Guid[] ids = Ids(3);
        DateTime before = DateTime.UtcNow;
        _eventStore.FindAccountsWithPotentiallyExpiredPointsAsync(Arg.Any<DateTime>(), Arg.Any<int>(), Arg.Is<int>(0), Arg.Any<CancellationToken>())
            .Returns(ids);

        await RunFirstCycleAsync(() => _accountService.ReceivedCalls().Count() >= 3);

        foreach (Guid id in ids)
            await _accountService.Received(1).ExpirePointsAsync(id, Arg.Any<CancellationToken>());

        var call = _eventStore.ReceivedCalls().First();
        DateTime cutoff = (DateTime)call.GetArguments()[0]!;
        Assert.InRange(cutoff, before.AddDays(-90).AddSeconds(-1), DateTime.UtcNow.AddDays(-90).AddSeconds(1));
        Assert.Equal(100, (int)call.GetArguments()[1]!);
    }

    [Fact]
    public async Task FirstCycle_WithFullPage_ShouldFetchNextPageUntilEmptyOrPartial()
    {
        Guid[] page1 = Ids(100);
        Guid[] page2 = Ids(40);
        _eventStore.FindAccountsWithPotentiallyExpiredPointsAsync(Arg.Any<DateTime>(), Arg.Is<int>(100), Arg.Is<int>(0), Arg.Any<CancellationToken>()).Returns(page1);
        _eventStore.FindAccountsWithPotentiallyExpiredPointsAsync(Arg.Any<DateTime>(), Arg.Is<int>(100), Arg.Is<int>(100), Arg.Any<CancellationToken>()).Returns(page2);

        await RunFirstCycleAsync(() => _accountService.ReceivedCalls().Count() >= 140);

        Assert.Equal(140, _accountService.ReceivedCalls().Count());
        await _eventStore.DidNotReceive().FindAccountsWithPotentiallyExpiredPointsAsync(Arg.Any<DateTime>(), Arg.Any<int>(), Arg.Is<int>(200), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task FirstCycle_WithNoCandidates_ShouldNotExpireAnything()
    {
        _eventStore.FindAccountsWithPotentiallyExpiredPointsAsync(Arg.Any<DateTime>(), Arg.Any<int>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(Array.Empty<Guid>());

        await RunFirstCycleAsync(() => _eventStore.ReceivedCalls().Any());

        await _accountService.DidNotReceiveWithAnyArgs().ExpirePointsAsync(default, default);
    }

    [Fact]
    public async Task FirstCycle_WhenOneAccountFails_ShouldContinueWithTheOthers()
    {
        Guid[] ids = Ids(3);
        _eventStore.FindAccountsWithPotentiallyExpiredPointsAsync(Arg.Any<DateTime>(), Arg.Any<int>(), Arg.Is<int>(0), Arg.Any<CancellationToken>()).Returns(ids);
        _accountService.ExpirePointsAsync(ids[0], Arg.Any<CancellationToken>()).Returns(Task.FromException(new ConcurrencyException("conflict")));

        await RunFirstCycleAsync(() => _accountService.ReceivedCalls().Count() >= 3);

        await _accountService.Received(1).ExpirePointsAsync(ids[1], Arg.Any<CancellationToken>());
        await _accountService.Received(1).ExpirePointsAsync(ids[2], Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Stop_WhileProcessing_ShouldCancelWithoutError()
    {
        TaskCompletionSource started = new();
        _eventStore.FindAccountsWithPotentiallyExpiredPointsAsync(Arg.Any<DateTime>(), Arg.Any<int>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(async call =>
            {
                started.TrySetResult();
                await Task.Delay(Timeout.Infinite, (CancellationToken)call[3]);
                return (IReadOnlyCollection<Guid>)Array.Empty<Guid>();
            });

        await _service.StartAsync(CancellationToken.None);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));

        await _service.StopAsync(CancellationToken.None);

        Assert.True(_service.ExecuteTask is null || _service.ExecuteTask.IsCompleted);
    }
}
