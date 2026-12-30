using Rewardly.Application.Interfaces.Persistence;
using Rewardly.Domain.Aggregates;
using Rewardly.Domain.Interfaces.v1;
using Rewardly.IntegrationTests.Support;
using System.Net;
using System.Text.Json;

namespace Rewardly.IntegrationTests.Api;

public class ApiContractTests : IClassFixture<RewardlyApiFactory>
{
    private readonly RewardlyApiFactory _factory;
    private readonly HttpClient _client;

    public ApiContractTests(RewardlyApiFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
    }

    private async Task<(Guid UserId, Guid AccountId)> CreateAccountAsync()
    {
        Guid userId = Guid.NewGuid();
        HttpResponseMessage create = await _client.PostCommandAsync("account", new { userId }, HttpExtensions.NewKey());
        Assert.True(create.StatusCode == HttpStatusCode.Created, await create.Content.ReadAsStringAsync());

        HttpResponseMessage get = await _client.GetAsync($"{HttpExtensions.Base}/account/{userId}");
        Assert.Equal(HttpStatusCode.OK, get.StatusCode);
        Guid accountId = (await get.ReadJsonAsync()).GetProperty("data").GetProperty("id").GetGuid();
        return (userId, accountId);
    }

    #region Commands

    [Fact]
    public async Task PostAccount_WithOnlyHeaderKey_ShouldReturn201()
    {
        HttpResponseMessage response = await _client.PostRawAsync("account", new { userId = Guid.NewGuid() }, HttpExtensions.NewKey());

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    [Fact]
    public async Task PostAccount_ShouldReturn201WithSuccessEnvelope()
    {
        HttpResponseMessage response = await _client.PostCommandAsync("account", new { userId = Guid.NewGuid() }, HttpExtensions.NewKey());

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        JsonElement body = await response.ReadJsonAsync();
        Assert.True(body.GetProperty("success").GetBoolean());
        Assert.True(body.GetProperty("data").GetBoolean());
        Assert.Equal(0, body.GetProperty("errors").GetArrayLength());
    }

    [Fact]
    public async Task CommandEndpoints_ShouldReturn200OnSuccess()
    {
        (_, Guid id) = await CreateAccountAsync();

        Assert.Equal(HttpStatusCode.OK, (await _client.PostCommandAsync("credit", new { aggregateId = id, points = 500, reason = "bonus" }, HttpExtensions.NewKey())).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await _client.PostCommandAsync("debit", new { aggregateId = id, points = 50, reason = "purchase" }, HttpExtensions.NewKey())).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await _client.PostCommandAsync("redeem", new { aggregateId = id, rewardId = Guid.NewGuid(), points = 100 }, HttpExtensions.NewKey())).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await _client.PostCommandAsync("block", new { aggregateId = id, reason = "fraud" }, HttpExtensions.NewKey())).StatusCode);

        (_, Guid emptyId) = await CreateAccountAsync();
        Assert.Equal(HttpStatusCode.OK, (await _client.PostCommandAsync("cancel", new { aggregateId = emptyId, reason = "closing" }, HttpExtensions.NewKey())).StatusCode);

        Assert.Equal(5, _factory.EventStore.Count(id));
    }

    [Theory]
    [InlineData("account")]
    [InlineData("credit")]
    [InlineData("debit")]
    [InlineData("redeem")]
    [InlineData("block")]
    [InlineData("cancel")]
    public async Task CommandEndpoints_WithoutIdempotencyKeyHeader_ShouldReturn400(string route)
    {
        object body = new { userId = Guid.NewGuid(), aggregateId = Guid.NewGuid(), rewardId = Guid.NewGuid(), points = 1, reason = "r" };

        HttpResponseMessage response = await _client.PostCommandAsync(route, body, idempotencyKey: null);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    #endregion

    #region Errors

    [Fact]
    public async Task Credit_WithInvalidPoints_ShouldReturn400ProblemDetails()
    {
        (_, Guid id) = await CreateAccountAsync();

        HttpResponseMessage response = await _client.PostCommandAsync("credit", new { aggregateId = id, points = -5, reason = "x" }, HttpExtensions.NewKey());

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        JsonElement problem = await response.ReadJsonAsync();
        Assert.Equal(400, problem.GetProperty("status").GetInt32());
        Assert.Equal("INVALID_POINTS", problem.GetProperty("errorCode").GetString());
        Assert.Equal("/errors/invalid_points", problem.GetProperty("type").GetString());
        Assert.Equal($"{HttpExtensions.Base}/credit", problem.GetProperty("instance").GetString());
        Assert.False(string.IsNullOrEmpty(problem.GetProperty("traceId").GetString()));
        Assert.False(problem.TryGetProperty("stackTrace", out _));
    }

    [Fact]
    public async Task ErrorResponses_ShouldUseProblemJsonContentType()
    {
        (_, Guid id) = await CreateAccountAsync();

        HttpResponseMessage response = await _client.PostCommandAsync("credit", new { aggregateId = id, points = -5, reason = "x" }, HttpExtensions.NewKey());

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task Debit_WithInsufficientBalance_ShouldReturn400()
    {
        (_, Guid id) = await CreateAccountAsync();

        HttpResponseMessage response = await _client.PostCommandAsync("debit", new { aggregateId = id, points = 10, reason = "x" }, HttpExtensions.NewKey());

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("INSUFFICIENT_POINTS", (await response.ReadJsonAsync()).GetProperty("errorCode").GetString());
    }

    [Fact]
    public async Task Cancel_WithRemainingPoints_ShouldReturn400()
    {
        (_, Guid id) = await CreateAccountAsync();
        await _client.PostCommandAsync("credit", new { aggregateId = id, points = 10, reason = "x" }, HttpExtensions.NewKey());

        HttpResponseMessage response = await _client.PostCommandAsync("cancel", new { aggregateId = id, reason = "x" }, HttpExtensions.NewKey());

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("ACCOUNT_HAS_REMAINING_POINTS", (await response.ReadJsonAsync()).GetProperty("errorCode").GetString());
    }

    [Fact]
    public async Task Commands_OnUnknownAggregate_ShouldReturn404()
    {
        HttpResponseMessage response = await _client.PostCommandAsync("credit", new { aggregateId = Guid.NewGuid(), points = 10, reason = "x" }, HttpExtensions.NewKey());

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("AGGREGATE_NOT_FOUND", (await response.ReadJsonAsync()).GetProperty("errorCode").GetString());
    }

    [Fact]
    public async Task Credit_OnBlockedAccount_ShouldReturn400AccountInactive()
    {
        (_, Guid id) = await CreateAccountAsync();
        await _client.PostCommandAsync("block", new { aggregateId = id, reason = "fraud" }, HttpExtensions.NewKey());

        HttpResponseMessage response = await _client.PostCommandAsync("credit", new { aggregateId = id, points = 10, reason = "x" }, HttpExtensions.NewKey());

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("ACCOUNT_INACTIVE", (await response.ReadJsonAsync()).GetProperty("errorCode").GetString());
    }

    [Fact]
    public async Task FailedCommand_ShouldReleaseIdempotencyKeySoTheCallerCanRetry()
    {
        (_, Guid id) = await CreateAccountAsync();
        string key = HttpExtensions.NewKey();
        var body = new { aggregateId = id, points = 10, reason = "x" };

        HttpResponseMessage failed = await _client.PostCommandAsync("debit", body, key);
        await _client.PostCommandAsync("credit", new { aggregateId = id, points = 10, reason = "fund" }, HttpExtensions.NewKey());
        HttpResponseMessage retried = await _client.PostCommandAsync("debit", body, key);

        Assert.Equal(HttpStatusCode.BadRequest, failed.StatusCode);
        Assert.Equal(HttpStatusCode.OK, retried.StatusCode);
    }

    [Fact]
    public async Task GetAccount_ForUnknownUser_ShouldReturn404()
    {
        HttpResponseMessage response = await _client.GetAsync($"{HttpExtensions.Base}/account/{Guid.NewGuid()}");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task GetTransactions_WithInvalidPaging_ShouldReturn400()
    {
        (Guid userId, _) = await CreateAccountAsync();

        HttpResponseMessage response = await _client.GetAsync($"{HttpExtensions.Base}/account/{userId}/transactions?page=0&pageSize=1000");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task UnknownRouteParameterFormat_ShouldNotReachController()
    {
        HttpResponseMessage response = await _client.GetAsync($"{HttpExtensions.Base}/account/not-a-guid");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    #endregion

    #region Idempotency

    [Fact]
    public async Task SameKeyAndPayload_ShouldReturnStoredResponseWithoutReExecuting()
    {
        (_, Guid id) = await CreateAccountAsync();
        string key = HttpExtensions.NewKey();
        var body = new { aggregateId = id, points = 100, reason = "bonus" };

        HttpResponseMessage first = await _client.PostCommandAsync("credit", body, key);
        int eventsAfterFirst = _factory.EventStore.Count(id);
        HttpResponseMessage second = await _client.PostCommandAsync("credit", body, key);

        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.Equal(await first.Content.ReadAsStringAsync(), await second.Content.ReadAsStringAsync());
        Assert.Equal(eventsAfterFirst, _factory.EventStore.Count(id));
    }

    [Fact]
    public async Task SameKeyWithDifferentPayload_ShouldReturn409()
    {
        (_, Guid id) = await CreateAccountAsync();
        string key = HttpExtensions.NewKey();
        await _client.PostCommandAsync("credit", new { aggregateId = id, points = 100, reason = "bonus" }, key);

        HttpResponseMessage conflict = await _client.PostCommandAsync("credit", new { aggregateId = id, points = 999, reason = "bonus" }, key);

        Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
        Assert.Equal("IDEMPOTENCY_CONFLICT", (await conflict.ReadJsonAsync()).GetProperty("errorCode").GetString());
    }

    [Fact]
    public async Task SameKeyAcrossDifferentCommands_ShouldReturn409()
    {
        (_, Guid id) = await CreateAccountAsync();
        string key = HttpExtensions.NewKey();
        await _client.PostCommandAsync("credit", new { aggregateId = id, points = 100, reason = "bonus" }, key);

        HttpResponseMessage conflict = await _client.PostCommandAsync("block", new { aggregateId = id, reason = "x" }, key);

        Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
    }

    [Fact]
    public async Task DifferentKeys_ShouldExecuteIndependently()
    {
        (_, Guid id) = await CreateAccountAsync();
        var body = new { aggregateId = id, points = 10, reason = "same" };

        await _client.PostCommandAsync("credit", body, HttpExtensions.NewKey());
        await _client.PostCommandAsync("credit", body, HttpExtensions.NewKey());

        Assert.Equal(3, _factory.EventStore.Count(id));
    }

    [Fact]
    public async Task RequestWhileSameKeyIsProcessing_ShouldReturn409InProgress_AndOnlyOneExecutionHappens()
    {
        (_, Guid id) = await CreateAccountAsync();
        string key = HttpExtensions.NewKey();
        var body = new { aggregateId = id, points = 10, reason = "x" };
        TaskCompletionSource entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _factory.EventStore.BeforeSave = async (aggregateId, _) =>
        {
            if (aggregateId != id)
                return;

            entered.TrySetResult();
            await release.Task;
        };

        try
        {
            Task<HttpResponseMessage> first = _client.PostCommandAsync("credit", body, key);
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));

            HttpResponseMessage second = await _client.PostCommandAsync("credit", body, key);

            Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
            Assert.Equal("IDEMPOTENCY_ALREADY_BEING_PROCESSED", (await second.ReadJsonAsync()).GetProperty("errorCode").GetString());

            release.SetResult();
            Assert.Equal(HttpStatusCode.OK, (await first).StatusCode);
            Assert.Equal(2, _factory.EventStore.Count(id));
        }
        finally
        {
            release.TrySetResult();
            _factory.EventStore.BeforeSave = null;
        }
    }

    [Fact]
    public async Task ConcurrentWritesToSameAggregate_ShouldReturn409ForTheLoser()
    {
        (_, Guid id) = await CreateAccountAsync();
        TaskCompletionSource entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int calls = 0;
        _factory.EventStore.BeforeSave = async (aggregateId, _) =>
        {
            if (aggregateId != id || Interlocked.Increment(ref calls) != 1)
                return;

            entered.TrySetResult();
            await release.Task;
        };

        try
        {
            Task<HttpResponseMessage> slow = _client.PostCommandAsync("credit", new { aggregateId = id, points = 10, reason = "slow" }, HttpExtensions.NewKey());
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));

            HttpResponseMessage fast = await _client.PostCommandAsync("credit", new { aggregateId = id, points = 20, reason = "fast" }, HttpExtensions.NewKey());
            release.SetResult();
            HttpResponseMessage loser = await slow;

            Assert.Equal(HttpStatusCode.OK, fast.StatusCode);
            Assert.Equal(HttpStatusCode.Conflict, loser.StatusCode);
            Assert.Equal("AGGREGATE_VERSION_CONFLICT", (await loser.ReadJsonAsync()).GetProperty("errorCode").GetString());
            Assert.Equal(2, _factory.EventStore.Count(id));
        }
        finally
        {
            release.TrySetResult();
            _factory.EventStore.BeforeSave = null;
        }
    }

    #endregion

    #region Queries

    [Fact]
    public async Task GetAccount_ShouldReturnProjectedAccount()
    {
        (Guid userId, Guid accountId) = await CreateAccountAsync();

        HttpResponseMessage response = await _client.GetAsync($"{HttpExtensions.Base}/account/{userId}");

        JsonElement data = (await response.ReadJsonAsync()).GetProperty("data");
        Assert.Equal(accountId, data.GetProperty("id").GetGuid());
        Assert.Equal(userId, data.GetProperty("userId").GetGuid());
        Assert.Equal(0, data.GetProperty("balance").GetInt32());
        Assert.Equal("Active", data.GetProperty("status").GetString());
    }

    [Fact]
    public async Task GetBalance_AndTransactions_ShouldReturn200ForExistingAccount()
    {
        (Guid userId, _) = await CreateAccountAsync();

        HttpResponseMessage balance = await _client.GetAsync($"{HttpExtensions.Base}/account/{userId}/balance");
        HttpResponseMessage transactions = await _client.GetAsync($"{HttpExtensions.Base}/account/{userId}/transactions");

        Assert.Equal(HttpStatusCode.OK, balance.StatusCode);
        Assert.Equal(userId, (await balance.ReadJsonAsync()).GetProperty("data").GetProperty("userId").GetGuid());
        Assert.Equal(HttpStatusCode.OK, transactions.StatusCode);
        JsonElement data = (await transactions.ReadJsonAsync()).GetProperty("data");
        Assert.Equal(1, data.GetProperty("page").GetInt32());
        Assert.Equal(10, data.GetProperty("pageSize").GetInt32());
    }

    #endregion
}
