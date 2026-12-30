using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Rewardly.Application.Interfaces.Services.v1;
using Rewardly.Domain.Aggregates;
using Rewardly.Domain.DomainEvents.v1;
using Rewardly.Domain.Entities;
using Rewardly.Domain.Enums;
using Rewardly.Domain.Interfaces.v1;
using Rewardly.Infra.BackgroundServices;
using Rewardly.IntegrationTests.Support;
using System.Net;
using System.Text.Json;

namespace Rewardly.IntegrationTests.EndToEnd;

/// <summary>
/// Fluxos completos API → Application → Domain → stores. A mesma lógica roda contra stores em memória (sempre)
/// e contra MongoDB real (quando disponível).
/// </summary>
internal static class Flows
{
    public static async Task<(Guid UserId, Guid AccountId)> CreateAccountAsync(HttpClient client)
    {
        Guid userId = Guid.NewGuid();
        HttpResponseMessage create = await client.PostCommandAsync("account", new { userId }, HttpExtensions.NewKey());
        Assert.True(create.StatusCode == HttpStatusCode.Created, await create.Content.ReadAsStringAsync());

        HttpResponseMessage get = await client.GetAsync($"{HttpExtensions.Base}/account/{userId}");
        Assert.Equal(HttpStatusCode.OK, get.StatusCode);
        return (userId, (await get.ReadJsonAsync()).GetProperty("data").GetProperty("id").GetGuid());
    }

    public static Task<RewardlyAccount> LoadAggregateAsync(RewardlyApiFactory factory, Guid accountId)
        => factory.ResolveAsync(sp => sp.GetRequiredService<IRepository<RewardlyAccount>>().FindOneAsync(accountId, default));

    public static Task<IReadOnlyCollection<IEvent>> LoadEventsAsync(RewardlyApiFactory factory, Guid accountId)
        => factory.ResolveAsync(sp => sp.GetRequiredService<IEventStore>().LoadAsync(accountId, 0, default));

    public static async Task AccountLifecycleAsync(RewardlyApiFactory factory)
    {
        HttpClient client = factory.CreateClient();
        (_, Guid id) = await CreateAccountAsync(client);

        Assert.Equal(HttpStatusCode.OK, (await client.PostCommandAsync("credit", new { aggregateId = id, points = 500, reason = "bonus" }, HttpExtensions.NewKey())).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PostCommandAsync("debit", new { aggregateId = id, points = 100, reason = "purchase" }, HttpExtensions.NewKey())).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PostCommandAsync("redeem", new { aggregateId = id, rewardId = Guid.NewGuid(), points = 150 }, HttpExtensions.NewKey())).StatusCode);

        RewardlyAccount account = await LoadAggregateAsync(factory, id);
        Assert.Equal(250, account.Balance.Value);
        Assert.Equal(4, account.Version);

        HttpResponseMessage cancelWithBalance = await client.PostCommandAsync("cancel", new { aggregateId = id, reason = "x" }, HttpExtensions.NewKey());
        Assert.Equal(HttpStatusCode.BadRequest, cancelWithBalance.StatusCode);
        Assert.Equal("ACCOUNT_HAS_REMAINING_POINTS", (await cancelWithBalance.ReadJsonAsync()).GetProperty("errorCode").GetString());

        Assert.Equal(HttpStatusCode.OK, (await client.PostCommandAsync("block", new { aggregateId = id, reason = "fraud" }, HttpExtensions.NewKey())).StatusCode);
        HttpResponseMessage creditBlocked = await client.PostCommandAsync("credit", new { aggregateId = id, points = 10, reason = "x" }, HttpExtensions.NewKey());
        Assert.Equal(HttpStatusCode.BadRequest, creditBlocked.StatusCode);
        Assert.Equal("ACCOUNT_INACTIVE", (await creditBlocked.ReadJsonAsync()).GetProperty("errorCode").GetString());

        IReadOnlyCollection<IEvent> events = await LoadEventsAsync(factory, id);
        Assert.Equal(
            new[] { typeof(AccountCreated), typeof(PointsCredited), typeof(PointsDebited), typeof(RewardRedeemed), typeof(AccountBlocked) },
            events.Select(e => e.GetType()).ToArray());
        Assert.Equal(AccountStatus.Blocked, (await LoadAggregateAsync(factory, id)).Status);
    }

    public static async Task IdempotentCreditAsync(RewardlyApiFactory factory)
    {
        HttpClient client = factory.CreateClient();
        (_, Guid id) = await CreateAccountAsync(client);
        string key = HttpExtensions.NewKey();
        var body = new { aggregateId = id, points = 100, reason = "bonus" };

        HttpResponseMessage first = await client.PostCommandAsync("credit", body, key);
        HttpResponseMessage replay = await client.PostCommandAsync("credit", body, key);
        HttpResponseMessage different = await client.PostCommandAsync("credit", new { aggregateId = id, points = 101, reason = "bonus" }, key);

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(await first.Content.ReadAsStringAsync(), await replay.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.Conflict, different.StatusCode);
        RewardlyAccount account = await LoadAggregateAsync(factory, id);
        Assert.Equal(100, account.Balance.Value);
        Assert.Equal(2, (await LoadEventsAsync(factory, id)).Count);
    }

    public static async Task ConcurrentSameKeyAsync(RewardlyApiFactory factory)
    {
        HttpClient client = factory.CreateClient();
        (_, Guid id) = await CreateAccountAsync(client);
        string key = HttpExtensions.NewKey();
        var body = new { aggregateId = id, points = 40, reason = "race" };

        HttpResponseMessage[] responses = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => client.PostCommandAsync("credit", body, key)));

        Assert.All(responses, r => Assert.Contains(r.StatusCode, new[] { HttpStatusCode.OK, HttpStatusCode.Conflict }));
        Assert.Contains(responses, r => r.StatusCode == HttpStatusCode.OK);
        Assert.Equal(40, (await LoadAggregateAsync(factory, id)).Balance.Value);
        Assert.Equal(2, (await LoadEventsAsync(factory, id)).Count);
    }

    public static async Task SnapshotFlowAsync(RewardlyApiFactory factory)
    {
        HttpClient client = factory.CreateClient();
        (_, Guid id) = await CreateAccountAsync(client);

        for (int i = 0; i < 99; i++)
            Assert.Equal(HttpStatusCode.OK, (await client.PostCommandAsync("credit", new { aggregateId = id, points = i % 5 + 1, reason = "bulk" }, HttpExtensions.NewKey())).StatusCode);

        Snapshot? snapshot = await factory.ResolveAsync(sp => sp.GetRequiredService<ISnapshotStore>().FindLatestAsync(id, typeof(RewardlyAccount).FullName!, default));
        Assert.NotNull(snapshot);
        Assert.Equal(100, snapshot!.Version);

        Assert.Equal(HttpStatusCode.OK, (await client.PostCommandAsync("debit", new { aggregateId = id, points = 7, reason = "after" }, HttpExtensions.NewKey())).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PostCommandAsync("credit", new { aggregateId = id, points = 3, reason = "after" }, HttpExtensions.NewKey())).StatusCode);

        RewardlyAccount viaRepository = await LoadAggregateAsync(factory, id);
        RewardlyAccount fullReplay = RewardlyAccount.FromHistory(await LoadEventsAsync(factory, id));

        Assert.Equal(102, viaRepository.Version);
        Assert.Equal(fullReplay.Balance.Value, viaRepository.Balance.Value);
        Assert.Equal(fullReplay.Status, viaRepository.Status);
        Assert.Equal(fullReplay.PointsLots.Select(l => (l.Id, l.Points, l.RemainingPoints)), viaRepository.PointsLots.Select(l => (l.Id, l.Points, l.RemainingPoints)));
    }

    public static async Task ExpirationFlowAsync(RewardlyApiFactory factory)
    {
        Guid id = Guid.NewGuid();
        RewardlyAccount account = RewardlyAccount.Create(id, Guid.NewGuid());
        account.CreditPoint(100, "old");
        account.CreditPoint(200, "recent");
        account.DebitPoints(30, "consumes the oldest lot");
        IReadOnlyCollection<IEvent> events = account.GetUncommittedEvents().ToList();
        Dictionary<int, DateTime> dates = new()
        {
            [1] = DateTime.UtcNow.AddDays(-130),
            [2] = DateTime.UtcNow.AddDays(-120),
            [3] = DateTime.UtcNow.AddDays(-10),
            [4] = DateTime.UtcNow.AddDays(-5)
        };
        await factory.SeedBackdatedAsync(events, e => dates[e.Version]);

        using PointsExpirationBackgroundService service = new(
            factory.Services.GetRequiredService<IServiceScopeFactory>(),
            NullLogger<PointsExpirationBackgroundService>.Instance);
        await service.StartAsync(default);

        IReadOnlyCollection<IEvent> persisted = Array.Empty<IEvent>();
        for (int i = 0; i < 200 && !persisted.OfType<PointsExpired>().Any(); i++)
        {
            await Task.Delay(50);
            persisted = await LoadEventsAsync(factory, id);
        }

        await service.StopAsync(default);

        PointsExpired expired = Assert.Single(persisted.OfType<PointsExpired>());
        Assert.Equal(70, expired.Points);
        RewardlyAccount after = await LoadAggregateAsync(factory, id);
        Assert.Equal(200, after.Balance.Value);
        Assert.Equal(new[] { 0, 200 }, after.PointsLots.Select(l => l.RemainingPoints).ToArray());

        await factory.ResolveAsync(async sp =>
        {
            await sp.GetRequiredService<IRewardlyAccountService>().ExpirePointsAsync(id, default);
            return true;
        });
        Assert.Single((await LoadEventsAsync(factory, id)).OfType<PointsExpired>());
    }
}

public class InMemoryEndToEndTests : IClassFixture<RewardlyApiFactory>
{
    private readonly RewardlyApiFactory _factory;

    public InMemoryEndToEndTests(RewardlyApiFactory factory) => _factory = factory;

    [Fact]
    public Task AccountLifecycle_ShouldFollowBusinessRulesAndPersistEvents() => Flows.AccountLifecycleAsync(_factory);

    [Fact]
    public Task IdempotentCredit_ShouldNotDuplicateBalanceOrHistory() => Flows.IdempotentCreditAsync(_factory);

    [Fact]
    public Task ConcurrentRequestsWithSameKey_ShouldExecuteTheCommandOnce() => Flows.ConcurrentSameKeyAsync(_factory);

    [Fact]
    public Task Snapshot_ShouldBeCreatedAndYieldSameStateAsFullReplay() => Flows.SnapshotFlowAsync(_factory);

    [Fact]
    public Task Expiration_ShouldExpireOnlyOldRemainingPointsOnce() => Flows.ExpirationFlowAsync(_factory);

    /// <summary>
    /// BUG conhecido: as projeções localizam a conta com FindAsync(AggregateId), mas o repositório de leitura
    /// busca por UserId; saldo e transações do read model nunca são atualizados.
    /// </summary>
    [Fact]
    public async Task Replay_ShouldRebuildMissingReadModelFromEventStore()
    {
        Guid accountId = Guid.NewGuid();
        Guid userId = Guid.NewGuid();
        RewardlyAccount account = RewardlyAccount.Create(accountId, userId);
        account.CreditPoint(100, "a");
        account.DebitPoints(30, "b");
        account.RewardRedeem(Guid.NewGuid(), 20);
        await _factory.SeedBackdatedAsync(account.GetUncommittedEvents().ToList(), _ => DateTime.UtcNow);

        await _factory.ResolveAsync(async sp => { await sp.GetRequiredService<IProjectionReplayService>().ReplayAsync(accountId, default); return true; });

        HttpClient client = _factory.CreateClient();
        JsonElement balance = (await (await client.GetAsync($"{HttpExtensions.Base}/account/{userId}/balance")).ReadJsonAsync()).GetProperty("data");
        JsonElement transactions = (await (await client.GetAsync($"{HttpExtensions.Base}/account/{userId}/transactions")).ReadJsonAsync()).GetProperty("data");
        Assert.Equal(50, balance.GetProperty("balance").GetInt32());
        Assert.Equal(3, transactions.GetProperty("totalItems").GetInt32());
    }

    [Fact]
    public async Task Replay_ExecutedRepeatedly_ShouldBeIdempotent()
    {
        HttpClient client = _factory.CreateClient();
        (Guid userId, Guid id) = await Flows.CreateAccountAsync(client);
        await client.PostCommandAsync("credit", new { aggregateId = id, points = 100, reason = "bonus" }, HttpExtensions.NewKey());
        await client.PostCommandAsync("debit", new { aggregateId = id, points = 30, reason = "purchase" }, HttpExtensions.NewKey());
        await client.PostCommandAsync("block", new { aggregateId = id, reason = "fraud" }, HttpExtensions.NewKey());

        for (int i = 0; i < 3; i++)
            await _factory.ResolveAsync(async sp => { await sp.GetRequiredService<IProjectionReplayService>().ReplayAsync(id, default); return true; });

        JsonElement account = (await (await client.GetAsync($"{HttpExtensions.Base}/account/{userId}")).ReadJsonAsync()).GetProperty("data");
        JsonElement transactions = (await (await client.GetAsync($"{HttpExtensions.Base}/account/{userId}/transactions")).ReadJsonAsync()).GetProperty("data");
        Assert.Equal(70, account.GetProperty("balance").GetInt32());
        Assert.Equal("Blocked", account.GetProperty("status").GetString());
        Assert.Equal(2, transactions.GetProperty("totalItems").GetInt32());
    }

    [Fact]
    public async Task ReadModel_ShouldReflectBalanceAndTransactionsAfterCommands()
    {
        HttpClient client = _factory.CreateClient();
        (Guid userId, Guid id) = await Flows.CreateAccountAsync(client);
        await client.PostCommandAsync("credit", new { aggregateId = id, points = 100, reason = "bonus" }, HttpExtensions.NewKey());
        await client.PostCommandAsync("debit", new { aggregateId = id, points = 30, reason = "purchase" }, HttpExtensions.NewKey());

        JsonElement balance = (await (await client.GetAsync($"{HttpExtensions.Base}/account/{userId}/balance")).ReadJsonAsync()).GetProperty("data");
        JsonElement transactions = (await (await client.GetAsync($"{HttpExtensions.Base}/account/{userId}/transactions")).ReadJsonAsync()).GetProperty("data");

        Assert.Equal(70, balance.GetProperty("balance").GetInt32());
        Assert.Equal(2, transactions.GetProperty("totalItems").GetInt32());
    }
}

public class MongoEndToEndTests : IClassFixture<MongoEndToEndTests.MongoApiFixture>
{
    public sealed class MongoApiFixture : IAsyncLifetime
    {
        public RewardlyApiFactory? Factory { get; private set; }

        public async Task InitializeAsync()
        {
            if (MongoTestServer.IsAvailable)
                Factory = RewardlyApiFactory.WithMongo(await MongoTestServer.GetConnectionStringAsync());
        }

        public Task DisposeAsync()
        {
            Factory?.Dispose();
            return Task.CompletedTask;
        }
    }

    private readonly MongoApiFixture _fixture;

    public MongoEndToEndTests(MongoApiFixture fixture) => _fixture = fixture;

    [MongoFact]
    public Task AccountLifecycle_OnRealMongo() => Flows.AccountLifecycleAsync(_fixture.Factory!);

    [MongoFact]
    public Task IdempotentCredit_OnRealMongo() => Flows.IdempotentCreditAsync(_fixture.Factory!);

    [MongoFact]
    public Task ConcurrentRequestsWithSameKey_OnRealMongo_ShouldExecuteTheCommandOnce() => Flows.ConcurrentSameKeyAsync(_fixture.Factory!);

    [MongoFact]
    public Task Snapshot_OnRealMongo() => Flows.SnapshotFlowAsync(_fixture.Factory!);

    [MongoFact]
    public Task Expiration_OnRealMongo() => Flows.ExpirationFlowAsync(_fixture.Factory!);
}
