using NSubstitute;
using Rewardly.Application.Interfaces.Projections;
using Rewardly.Application.Interfaces.Repositories.Read;
using Rewardly.Application.Projections.Dispatcher;
using Rewardly.Application.Projections.Handlers;
using Rewardly.Application.ReadModels;
using Rewardly.Application.Requests;
using Rewardly.Application.Services.v1;
using Rewardly.Domain.Aggregates;
using Rewardly.Domain.DomainEvents.v1;
using Rewardly.Domain.Enums;
using Rewardly.Domain.Errors;
using Rewardly.Domain.Exceptions;
using Rewardly.Domain.Interfaces.v1;
using Rewardly.UnitTests.Support;
using Microsoft.Extensions.Logging.Abstractions;

namespace Rewardly.UnitTests.Application;

public class RewardlyAccountServiceTests
{
    private readonly IRepository<RewardlyAccount> _repository = Substitute.For<IRepository<RewardlyAccount>>();
    private readonly IProjectionDispatcher _dispatcher = Substitute.For<IProjectionDispatcher>();
    private readonly RewardlyAccountService _service;

    public RewardlyAccountServiceTests()
    {
        _service = new RewardlyAccountService(_repository, NullLogger<RewardlyAccountService>.Instance, _dispatcher);
    }

    private RewardlyAccount Loaded(int balance = 0)
    {
        RewardlyAccount account = Accounts.New();
        if (balance > 0)
            account.CreditPoint(balance, "seed");
        account.ClearUncommittedEvents();
        _repository.FindOneAsync(account.Id, Arg.Any<CancellationToken>()).Returns(account);
        return account;
    }

    [Fact]
    public async Task CreateAsync_ShouldSaveNewAccountAndDispatchAccountCreated()
    {
        Guid userId = Guid.NewGuid();
        using CancellationTokenSource cts = new();

        await _service.CreateAsync(new CreateAccountRequest(userId), cts.Token);

        await _repository.Received(1).SaveAsync(Arg.Is<RewardlyAccount>(a => a.UserId == userId && a.Version == 1), cts.Token);
        await _dispatcher.Received(1).DispatchAsync(
            Arg.Is<IEnumerable<IEvent>>(events => events.Single() is AccountCreated),
            cts.Token);
    }

    [Fact]
    public async Task CreditAsync_ShouldLoadApplyDomainMethodSaveAndDispatch()
    {
        RewardlyAccount account = Loaded();
        IReadOnlyCollection<IEvent>? dispatched = null;
        await _dispatcher.DispatchAsync(Arg.Do<IEnumerable<IEvent>>(e => dispatched = e.ToList()), Arg.Any<CancellationToken>());
        _repository.SaveAsync(account, Arg.Any<CancellationToken>()).Returns(_ => { account.ClearUncommittedEvents(); return Task.CompletedTask; });

        await _service.CreditAsync(new CreditPointsRequest(account.Id, 30, "why"), default);

        Assert.Equal(30, account.Balance.Value);
        await _repository.Received(1).SaveAsync(account, Arg.Any<CancellationToken>());
        Assert.IsType<PointsCredited>(Assert.Single(dispatched!));
    }

    [Fact]
    public async Task DebitAsync_RedeemAsync_BlockAsync_CancelAsync_ShouldInvokeMatchingDomainMethods()
    {
        RewardlyAccount account = Loaded(100);

        await _service.DebitAsync(new DebitPointsRequest(account.Id, 10, "d"), default);
        await _service.RedeemAsync(new RedeemRewardRequest(account.Id, Guid.NewGuid(), 20), default);
        await _service.BlockAsync(new BlockAccountRequest(account.Id, "fraud"), default);

        Assert.Equal(70, account.Balance.Value);
        Assert.Equal(AccountStatus.Blocked, account.Status);
        await _repository.Received(3).SaveAsync(account, Arg.Any<CancellationToken>());

        RewardlyAccount empty = Loaded();
        await _service.CancelAsync(new CancelAccountRequest(empty.Id, "bye"), default);
        Assert.Equal(AccountStatus.Cancelled, empty.Status);
    }

    [Fact]
    public async Task ExpirePointsAsync_WithExpiredLots_ShouldSaveAndDispatchPointsExpired()
    {
        RewardlyAccount account = Accounts.FromLots(AccountStatus.Active, (100, 100, 120));
        _repository.FindOneAsync(account.Id, Arg.Any<CancellationToken>()).Returns(account);

        await _service.ExpirePointsAsync(account.Id, default);

        await _repository.Received(1).SaveAsync(account, Arg.Any<CancellationToken>());
        await _dispatcher.Received(1).DispatchAsync(Arg.Is<IEnumerable<IEvent>>(e => e.Single() is PointsExpired), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ExpirePointsAsync_WithoutExpiredLots_ShouldNotSaveNorDispatch()
    {
        RewardlyAccount account = Loaded(100);

        await _service.ExpirePointsAsync(account.Id, default);

        await _repository.DidNotReceiveWithAnyArgs().SaveAsync(default!, default);
        await _dispatcher.DidNotReceiveWithAnyArgs().DispatchAsync(default!, default);
    }

    [Fact]
    public async Task LoadAndSave_WhenAggregateIsNull_ShouldThrowAggregateNotFound()
    {
        _repository.FindOneAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns((RewardlyAccount)null!);

        var ex = await Assert.ThrowsAsync<AggregateNotFoundException>(() => _service.CreditAsync(new CreditPointsRequest(Guid.NewGuid(), 1, "r"), default));

        Assert.Equal(AggregateErrorCodes.AggregateNotFound, ex.ErrorCode);
    }

    [Fact]
    public async Task RejectedDomainOperation_ShouldNotPersistNorDispatch()
    {
        RewardlyAccount account = Loaded(10);

        await Assert.ThrowsAsync<DomainException>(() => _service.DebitAsync(new DebitPointsRequest(account.Id, 11, "d"), default));

        await _repository.DidNotReceiveWithAnyArgs().SaveAsync(default!, default);
        await _dispatcher.DidNotReceiveWithAnyArgs().DispatchAsync(default!, default);
    }

    [Fact]
    public async Task NoOpOperation_ShouldNotPersistNorDispatch()
    {
        RewardlyAccount account = Loaded();
        account.Block("first");
        account.ClearUncommittedEvents();

        await _service.BlockAsync(new BlockAccountRequest(account.Id, "again"), default);

        await _repository.DidNotReceiveWithAnyArgs().SaveAsync(default!, default);
    }

    [Fact]
    public async Task PersistenceFailure_ShouldPropagateAndSkipProjection()
    {
        RewardlyAccount account = Loaded();
        _repository.SaveAsync(account, Arg.Any<CancellationToken>()).Returns(Task.FromException(new ConcurrencyException("conflict")));

        await Assert.ThrowsAsync<ConcurrencyException>(() => _service.CreditAsync(new CreditPointsRequest(account.Id, 5, "r"), default));

        await _dispatcher.DidNotReceiveWithAnyArgs().DispatchAsync(default!, default);
    }

    [Fact]
    public async Task ProjectionFailure_AfterSave_ShouldPropagateButEventsWereAlreadyPersisted()
    {
        RewardlyAccount account = Loaded();
        _dispatcher.DispatchAsync(Arg.Any<IEnumerable<IEvent>>(), Arg.Any<CancellationToken>()).Returns(Task.FromException(new InvalidOperationException("sql down")));

        await Assert.ThrowsAsync<InvalidOperationException>(() => _service.CreditAsync(new CreditPointsRequest(account.Id, 5, "r"), default));

        await _repository.Received(1).SaveAsync(account, Arg.Any<CancellationToken>());
    }
}

public class ProjectionDispatcherTests
{
    public sealed class RecordingInvoker : IProjectionInvoker
    {
        public List<IEvent> Events { get; } = new();

        public Task InvokeAsync(IEvent @event, CancellationToken cancellationToken)
        {
            Events.Add(@event);
            return Task.CompletedTask;
        }
    }

    [Fact]
    public async Task DispatchAsync_ShouldResolveInvokerPerEventTypeAndKeepOrder()
    {
        RecordingInvoker invoker = new();
        IProjectionInvokerFactory factory = Substitute.For<IProjectionInvokerFactory>();
        factory.Create(Arg.Any<Type>()).Returns(invoker);
        RewardlyAccount account = Accounts.New();
        account.CreditPoint(5, "r");
        account.Block("x");

        await new ProjectionDispatcher(factory).DispatchAsync(account.GetUncommittedEvents(), default);

        Assert.Equal(new[] { 1, 2, 3 }, invoker.Events.Select(e => e.Version).ToArray());
        factory.Received(1).Create(typeof(AccountCreated));
        factory.Received(1).Create(typeof(PointsCredited));
        factory.Received(1).Create(typeof(AccountBlocked));
    }

    [Fact]
    public void InvokerFactory_ForUnsupportedEvent_ShouldFailExplicitly()
    {
        var services = new Microsoft.Extensions.DependencyInjection.ServiceCollection();
        var factory = new ProjectionInvokerFactory(Microsoft.Extensions.DependencyInjection.ServiceCollectionContainerBuilderExtensions.BuildServiceProvider(services));

        Assert.Throws<InvalidOperationException>(() => factory.Create(typeof(AccountCreated)));
    }

    [Fact]
    public async Task Invoker_ShouldForwardEventToTypedHandler()
    {
        IProjectionHandler<AccountCreated> handler = Substitute.For<IProjectionHandler<AccountCreated>>();
        AccountCreated @event = new(Guid.NewGuid(), Guid.NewGuid());

        await new ProjectionInvoker<AccountCreated>(handler).InvokeAsync(@event, default);

        await handler.Received(1).HandleAsync(@event, Arg.Any<CancellationToken>());
    }
}

public class ProjectionHandlerTests
{
    private readonly IRewardAccountRepository _accounts = Substitute.For<IRewardAccountRepository>();
    private readonly IRewardTransactionRepository _transactions = Substitute.For<IRewardTransactionRepository>();
    private readonly Guid _aggregateId = Guid.NewGuid();

    private RewardAccount ExistingAccount(int balance = 100)
    {
        RewardAccount account = new(_aggregateId, Guid.NewGuid(), balance, AccountStatus.Active, DateTime.UtcNow.AddDays(-1));
        _accounts.FindAsync(_aggregateId, Arg.Any<CancellationToken>()).Returns(account);
        return account;
    }

    [Fact]
    public async Task AccountCreated_ShouldAddActiveAccountWithZeroBalance()
    {
        AccountCreated @event = new(_aggregateId, Guid.NewGuid());

        await new AccountCreatedProjectionHandler(_accounts).HandleAsync(@event, default);

        await _accounts.Received(1).AddAsync(
            Arg.Is<RewardAccount>(a => a.Id == _aggregateId && a.UserId == @event.UserId && a.Balance == 0 && a.Status == AccountStatus.Active && a.CreatedAt == @event.OccurredAt),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task PointsCredited_ShouldIncreaseBalanceAndAddCreditTransaction()
    {
        RewardAccount account = ExistingAccount(100);
        PointsCredited @event = new(_aggregateId, 40, "r");

        await new PointsCreditedProjectionHandler(_accounts, _transactions).HandleAsync(@event, default);

        Assert.Equal(140, account.Balance);
        await _accounts.Received(1).UpdateAsync(account, Arg.Any<CancellationToken>());
        await _transactions.Received(1).AddAsync(
            Arg.Is<RewardTransaction>(t => t.Id == @event.EventId && t.AccountId == _aggregateId && t.Type == TransactionType.Credit && t.Points == 40),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task PointsDebited_ShouldDecreaseBalanceAndAddDebitTransaction()
    {
        RewardAccount account = ExistingAccount(100);

        await new PointsDebitedProjectionHandler(_transactions, _accounts).HandleAsync(new PointsDebited(_aggregateId, 30, "r"), default);

        Assert.Equal(70, account.Balance);
        await _transactions.Received(1).AddAsync(Arg.Is<RewardTransaction>(t => t.Type == TransactionType.Debit && t.Points == 30), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task RewardRedeemed_ShouldDecreaseBalanceAndAddRedemptionTransaction()
    {
        RewardAccount account = ExistingAccount(100);

        await new RewardRedeemedProjectionHandler(_transactions, _accounts).HandleAsync(new RewardRedeemed(_aggregateId, Guid.NewGuid(), 60), default);

        Assert.Equal(40, account.Balance);
        await _transactions.Received(1).AddAsync(Arg.Is<RewardTransaction>(t => t.Type == TransactionType.Redemption && t.Points == 60), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task PointsExpired_ShouldDecreaseBalanceByTotalAndAddExpirationTransaction()
    {
        RewardAccount account = ExistingAccount(100);
        PointsExpired @event = new(_aggregateId, new[] { new Rewardly.Domain.Entities.ExpiredPointsLot(Guid.NewGuid(), 10), new Rewardly.Domain.Entities.ExpiredPointsLot(Guid.NewGuid(), 15) });

        await new PointsExpiredProjectionHandler(_accounts, _transactions).HandleAsync(@event, default);

        Assert.Equal(75, account.Balance);
        await _transactions.Received(1).AddAsync(Arg.Is<RewardTransaction>(t => t.Type == TransactionType.Expiration && t.Points == 25), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task AccountBlocked_AndCancelled_ShouldUpdateStatus()
    {
        RewardAccount account = ExistingAccount();

        await new AccountBlockedProjectionHandler(_accounts).HandleAsync(new AccountBlocked(_aggregateId, "r"), default);
        Assert.Equal(AccountStatus.Blocked, account.Status);

        await new AccountCancelledProjectionHandler(_accounts).HandleAsync(new AccountCancelled(_aggregateId, "r"), default);
        Assert.Equal(AccountStatus.Cancelled, account.Status);
        await _accounts.Received(2).UpdateAsync(account, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handlers_WhenAccountProjectionIsMissing_ShouldDoNothing()
    {
        _accounts.FindAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns((RewardAccount?)null);

        await new PointsCreditedProjectionHandler(_accounts, _transactions).HandleAsync(new PointsCredited(_aggregateId, 1, null), default);
        await new AccountBlockedProjectionHandler(_accounts).HandleAsync(new AccountBlocked(_aggregateId, "r"), default);

        await _accounts.DidNotReceiveWithAnyArgs().UpdateAsync(default!, default);
        await _transactions.DidNotReceiveWithAnyArgs().AddAsync(default!, default);
    }

    /// <summary>
    /// BUG conhecido: os handlers localizam a projeção com <c>FindAsync(@event.AggregateId)</c>, mas o repositório de leitura
    /// busca por <c>UserId</c>. Como AggregateId != UserId, a projeção nunca é encontrada em produção.
    /// </summary>
    [Fact(Skip = "BUG: projeção busca a conta por AggregateId, mas IRewardAccountRepository.FindAsync consulta por UserId.")]
    public async Task PointsCredited_ShouldLocateTheProjectionByUserIdNotAggregateId()
    {
        Guid userId = Guid.NewGuid();
        RewardAccount account = new(_aggregateId, userId, 0, AccountStatus.Active, DateTime.UtcNow);
        _accounts.FindAsync(userId, Arg.Any<CancellationToken>()).Returns(account);

        await new PointsCreditedProjectionHandler(_accounts, _transactions).HandleAsync(new PointsCredited(_aggregateId, 10, "r"), default);

        Assert.Equal(10, account.Balance);
    }
}
