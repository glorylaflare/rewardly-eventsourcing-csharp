using NSubstitute;
using Rewardly.Application.Commands.v1.BlockAccount;
using Rewardly.Application.Commands.v1.CancelAccount;
using Rewardly.Application.Commands.v1.CreateAccount;
using Rewardly.Application.Commands.v1.CreditPoints;
using Rewardly.Application.Commands.v1.DebitPoints;
using Rewardly.Application.Commands.v1.RedeemReward;
using Rewardly.Application.Interfaces.Repositories.Read;
using Rewardly.Application.Interfaces.Services.v1;
using Rewardly.Application.Queries.v1.GetAccount;
using Rewardly.Application.Queries.v1.GetBalance;
using Rewardly.Application.Queries.v1.GetTransactions;
using Rewardly.Application.ReadModels;
using Rewardly.Application.Requests;
using Rewardly.Application.Responses;
using Rewardly.Domain.Enums;
using Rewardly.Domain.Errors;
using Rewardly.Domain.Exceptions;

namespace Rewardly.UnitTests.Application;

public class CommandHandlerTests
{
    private readonly IRewardlyAccountService _service = Substitute.For<IRewardlyAccountService>();
    private readonly Guid _aggregateId = Guid.NewGuid();

    [Fact]
    public async Task CreateAccount_ShouldMapRequestCallServiceAndReturnTrue()
    {
        Guid userId = Guid.NewGuid();
        using CancellationTokenSource cts = new();

        bool result = await new CreateAccountCommandHandler(_service).HandleAsync(new CreateAccountCommand(userId, "k"), cts.Token);

        Assert.True(result);
        await _service.Received(1).CreateAsync(Arg.Is<CreateAccountRequest>(r => r.UserId == userId), cts.Token);
    }

    [Fact]
    public async Task CreditPoints_ShouldMapRequestCallServiceAndReturnTrue()
    {
        using CancellationTokenSource cts = new();

        bool result = await new CreditPointsCommandHandler(_service).HandleAsync(new CreditPointsCommand(_aggregateId, 10, "why", "k"), cts.Token);

        Assert.True(result);
        await _service.Received(1).CreditAsync(Arg.Is<CreditPointsRequest>(r => r.AggregateId == _aggregateId && r.Points == 10 && r.Reason == "why"), cts.Token);
    }

    [Fact]
    public async Task DebitPoints_ShouldMapRequestCallServiceAndReturnTrue()
    {
        using CancellationTokenSource cts = new();

        bool result = await new DebitPointsCommandHandler(_service).HandleAsync(new DebitPointsCommand(_aggregateId, 7, "why", "k"), cts.Token);

        Assert.True(result);
        await _service.Received(1).DebitAsync(Arg.Is<DebitPointsRequest>(r => r.AggregateId == _aggregateId && r.Points == 7 && r.Reason == "why"), cts.Token);
    }

    [Fact]
    public async Task RedeemReward_ShouldMapRequestCallServiceAndReturnTrue()
    {
        Guid rewardId = Guid.NewGuid();
        using CancellationTokenSource cts = new();

        bool result = await new RedeemRewardCommandHandler(_service).HandleAsync(new RedeemRewardCommand(_aggregateId, rewardId, 50, "k"), cts.Token);

        Assert.True(result);
        await _service.Received(1).RedeemAsync(Arg.Is<RedeemRewardRequest>(r => r.AggregateId == _aggregateId && r.RewardId == rewardId && r.Points == 50), cts.Token);
    }

    [Fact]
    public async Task BlockAccount_ShouldMapRequestCallServiceAndReturnTrue()
    {
        using CancellationTokenSource cts = new();

        bool result = await new BlockAccountCommandHandler(_service).HandleAsync(new BlockAccountCommand(_aggregateId, "fraud", "k"), cts.Token);

        Assert.True(result);
        await _service.Received(1).BlockAsync(Arg.Is<BlockAccountRequest>(r => r.AggregateId == _aggregateId && r.Reason == "fraud"), cts.Token);
    }

    [Fact]
    public async Task CancelAccount_ShouldMapRequestCallServiceAndReturnTrue()
    {
        using CancellationTokenSource cts = new();

        bool result = await new CancelAccountCommandHandler(_service).HandleAsync(new CancelAccountCommand(_aggregateId, "closing", "k"), cts.Token);

        Assert.True(result);
        await _service.Received(1).CancelAsync(Arg.Is<CancelAccountRequest>(r => r.AggregateId == _aggregateId && r.Reason == "closing"), cts.Token);
    }

    [Fact]
    public async Task Handlers_ShouldPropagateServiceFailures()
    {
        _service.CreditAsync(Arg.Any<CreditPointsRequest>(), Arg.Any<CancellationToken>()).Returns(Task.FromException(new DomainException("x", "C")));
        _service.CreateAsync(Arg.Any<CreateAccountRequest>(), Arg.Any<CancellationToken>()).Returns(Task.FromException(new InvalidOperationException()));

        await Assert.ThrowsAsync<DomainException>(() => new CreditPointsCommandHandler(_service).HandleAsync(new CreditPointsCommand(_aggregateId, 1, "r", "k"), default));
        await Assert.ThrowsAsync<InvalidOperationException>(() => new CreateAccountCommandHandler(_service).HandleAsync(new CreateAccountCommand(Guid.NewGuid(), "k"), default));
    }
}

public class QueryHandlerTests
{
    private readonly IRewardAccountRepository _accounts = Substitute.For<IRewardAccountRepository>();
    private readonly IRewardTransactionRepository _transactions = Substitute.For<IRewardTransactionRepository>();
    private readonly Guid _userId = Guid.NewGuid();

    private RewardAccount Account(int balance = 120)
        => new(Guid.NewGuid(), _userId, balance, AccountStatus.Active, new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc), new DateTime(2025, 2, 1, 0, 0, 0, DateTimeKind.Utc));

    [Fact]
    public async Task GetAccount_ShouldMapReadModel()
    {
        RewardAccount account = Account();
        _accounts.FindByUserIdAsync(_userId, Arg.Any<CancellationToken>()).Returns(account);

        GetAccountResponse response = await new GetAccountQueryHandler(_accounts).HandleAsync(new GetAccountQuery(_userId), default);

        Assert.Equal(new GetAccountResponse(account.Id, _userId, 120, "Active", account.CreatedAt, account.UpdatedAt), response);
    }

    [Fact]
    public async Task GetAccount_WhenMissing_ShouldThrowAccountNotFound()
    {
        _accounts.FindByUserIdAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns((RewardAccount?)null);

        var ex = await Assert.ThrowsAsync<AccountNotFoundException>(() => new GetAccountQueryHandler(_accounts).HandleAsync(new GetAccountQuery(_userId), default));

        Assert.Equal(AccountErrorCodes.AccountNotFound, ex.ErrorCode);
    }

    [Fact]
    public async Task GetBalance_ShouldReturnUserAndBalance()
    {
        _accounts.FindByUserIdAsync(_userId, Arg.Any<CancellationToken>()).Returns(Account(42));

        GetBalanceResponse response = await new GetBalanceQueryHandler(_accounts).HandleAsync(new GetBalanceQuery(_userId), default);

        Assert.Equal(new GetBalanceResponse(_userId, 42), response);
    }

    [Fact]
    public async Task GetBalance_WhenMissing_ShouldThrowAccountNotFound()
    {
        _accounts.FindByUserIdAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns((RewardAccount?)null);

        await Assert.ThrowsAsync<AccountNotFoundException>(() => new GetBalanceQueryHandler(_accounts).HandleAsync(new GetBalanceQuery(_userId), default));
    }

    [Fact]
    public async Task GetTransactions_ShouldQueryByAccountIdAndComputePaging()
    {
        RewardAccount account = Account();
        _accounts.FindByUserIdAsync(_userId, Arg.Any<CancellationToken>()).Returns(account);
        RewardTransaction[] items =
        {
            new(Guid.NewGuid(), account.Id, TransactionType.Credit, 10, DateTime.UtcNow),
            new(Guid.NewGuid(), account.Id, TransactionType.Debit, 5, DateTime.UtcNow)
        };
        _transactions.FindAsync(account.Id, 2, 2, Arg.Any<CancellationToken>()).Returns(new PagedResult<RewardTransaction>(items, 5));

        GetTransactionsResponse response = await new GetTransactionsQueryHandler(_accounts, _transactions).HandleAsync(new GetTransactionsQuery(_userId, 2, 2), default);

        Assert.Equal(2, response.Page);
        Assert.Equal(2, response.PageSize);
        Assert.Equal(5, response.TotalItems);
        Assert.Equal(3, response.TotalPages);
        Assert.Equal(items.Select(i => (i.Id, i.Type, i.Points)), response.Items.Select(i => (i.Id, i.Type, i.Points)));
    }

    [Fact]
    public async Task GetTransactions_WithNoTransactions_ShouldReturnZeroPages()
    {
        RewardAccount account = Account();
        _accounts.FindByUserIdAsync(_userId, Arg.Any<CancellationToken>()).Returns(account);
        _transactions.FindAsync(account.Id, 1, 10, Arg.Any<CancellationToken>()).Returns(new PagedResult<RewardTransaction>(Array.Empty<RewardTransaction>(), 0));

        GetTransactionsResponse response = await new GetTransactionsQueryHandler(_accounts, _transactions).HandleAsync(new GetTransactionsQuery(_userId, 1, 10), default);

        Assert.Empty(response.Items);
        Assert.Equal(0, response.TotalPages);
    }

    [Fact]
    public async Task GetTransactions_WhenAccountMissing_ShouldThrowAndNotQueryTransactions()
    {
        _accounts.FindByUserIdAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns((RewardAccount?)null);

        await Assert.ThrowsAsync<AccountNotFoundException>(
            () => new GetTransactionsQueryHandler(_accounts, _transactions).HandleAsync(new GetTransactionsQuery(_userId, 1, 10), default));

        await _transactions.DidNotReceiveWithAnyArgs().FindAsync(default, default, default, default);
    }
}
