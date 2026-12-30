using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Rewardly.Application.Interfaces.Projections;
using Rewardly.Application.Interfaces.Services.v1;
using Rewardly.Application.IoC;
using Rewardly.Domain.Aggregates;
using Rewardly.Domain.Interfaces.v1;
using Rewardly.UnitTests.Support;

namespace Rewardly.UnitTests.Application;

public class ProjectionReplayServiceTests
{
    private readonly IEventStore _eventStore = Substitute.For<IEventStore>();
    private readonly IProjectionDispatcher _dispatcher = Substitute.For<IProjectionDispatcher>();
    private readonly ServiceProvider _provider;

    public ProjectionReplayServiceTests()
    {
        // A classe é internal; o acesso é feito pelo contrato registrado no DI da Application
        ServiceCollection services = new();
        services.AddLogging();
        services.AddApplication();
        services.AddScoped(_ => _eventStore);
        services.AddScoped(_ => _dispatcher);
        services.AddScoped(_ => Substitute.For<IRepository<RewardlyAccount>>());
        services.AddScoped(_ => Substitute.For<Rewardly.Application.Interfaces.Repositories.Read.IRewardAccountRepository>());
        services.AddScoped(_ => Substitute.For<Rewardly.Application.Interfaces.Repositories.Read.IRewardTransactionRepository>());
        services.AddScoped(_ => Substitute.For<Rewardly.Application.Interfaces.Repositories.Read.IRewardProjectionRepository>());
        _provider = services.BuildServiceProvider();
    }

    private IProjectionReplayService Create() => _provider.CreateScope().ServiceProvider.GetRequiredService<IProjectionReplayService>();

    [Fact]
    public async Task ReplayAsync_ShouldLoadFullHistoryAndDispatchAllEventsInOrder()
    {
        (RewardlyAccount account, List<IEvent> events) = Accounts.WithHistory(6);
        _eventStore.LoadAsync(account.Id, 0, Arg.Any<CancellationToken>()).Returns(events);
        List<IEvent>? dispatched = null;
        await _dispatcher.DispatchAsync(Arg.Do<IEnumerable<IEvent>>(e => dispatched = e.ToList()), Arg.Any<CancellationToken>());
        using CancellationTokenSource cts = new();

        await Create().ReplayAsync(account.Id, cts.Token);

        await _eventStore.Received(1).LoadAsync(account.Id, Arg.Is<int>(0), cts.Token);
        Assert.Equal(events.Select(e => e.Version), dispatched!.Select(e => e.Version));
        await _dispatcher.Received(1).DispatchAsync(Arg.Any<IEnumerable<IEvent>>(), cts.Token);
    }

    [Fact]
    public async Task ReplayAsync_ForAggregateWithoutEvents_ShouldNotDispatch()
    {
        _eventStore.LoadAsync(Arg.Any<Guid>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(Array.Empty<IEvent>());

        await Create().ReplayAsync(Guid.NewGuid(), default);

        await _dispatcher.DidNotReceiveWithAnyArgs().DispatchAsync(default!, default);
    }

    [Fact]
    public async Task ReplayAsync_WhenEventStoreFails_ShouldPropagateAndNotDispatch()
    {
        _eventStore.LoadAsync(Arg.Any<Guid>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns<IReadOnlyCollection<IEvent>>(_ => throw new TimeoutException());

        await Assert.ThrowsAsync<TimeoutException>(() => Create().ReplayAsync(Guid.NewGuid(), default));

        await _dispatcher.DidNotReceiveWithAnyArgs().DispatchAsync(default!, default);
    }

    [Fact]
    public async Task ReplayAsync_WhenDispatchFails_ShouldPropagate()
    {
        (RewardlyAccount account, List<IEvent> events) = Accounts.WithHistory(2);
        _eventStore.LoadAsync(account.Id, 0, Arg.Any<CancellationToken>()).Returns(events);
        _dispatcher.DispatchAsync(Arg.Any<IEnumerable<IEvent>>(), Arg.Any<CancellationToken>()).Returns(Task.FromException(new InvalidOperationException("sql down")));

        await Assert.ThrowsAsync<InvalidOperationException>(() => Create().ReplayAsync(account.Id, default));
    }
}
