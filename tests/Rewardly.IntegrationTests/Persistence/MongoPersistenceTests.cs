using Microsoft.Extensions.Logging.Abstractions;
using MongoDB.Bson;
using MongoDB.Driver;
using Rewardly.Domain.Aggregates;
using Rewardly.Domain.DomainEvents.v1;
using Rewardly.Domain.Entities;
using Rewardly.Domain.Enums;
using Rewardly.Domain.Exceptions;
using Rewardly.Domain.Interfaces.v1;
using Rewardly.Infra.Config;
using Rewardly.Infra.Mapper;
using Rewardly.Infra.Persistence;
using Rewardly.Infra.Persistence.Documents;
using Rewardly.Infra.Persistence.Repositories.Write;
using Rewardly.IntegrationTests.Support;
using System.Text.Json;

namespace Rewardly.IntegrationTests.Persistence;

/// <summary>Contexto MongoDB isolado (banco único) com os índices reais criados pelo MongoDbInitializer.</summary>
public sealed class MongoContext
{
    public required IMongoDatabase Database { get; init; }
    public required IMongoCollection<EventDocument> Events { get; init; }
    public required IMongoCollection<IdempotencyDocument> Idempotency { get; init; }
    public required IMongoCollection<SnapshotDocument> Snapshots { get; init; }
    public required MongoDbInitializer Initializer { get; init; }

    public MongoEventStore EventStore => new(Events);
    public MongoSnapshotStore SnapshotStore => new(Snapshots);
    public MongoIdempotencyStore IdempotencyStore => new(Idempotency);
    public RewardlyAccountRepository Repository => new(EventStore, SnapshotStore, NullLogger<RewardlyAccountRepository>.Instance);

    public static async Task<MongoContext> CreateAsync(bool initialize = true)
    {
        MongoSerialization.Configure();
        IMongoDatabase database = await MongoTestServer.CreateDatabaseAsync();
        IMongoCollection<EventDocument> events = database.GetCollection<EventDocument>("Events");
        IMongoCollection<IdempotencyDocument> idempotency = database.GetCollection<IdempotencyDocument>("Idempotency");
        IMongoCollection<SnapshotDocument> snapshots = database.GetCollection<SnapshotDocument>("Snapshot");
        MongoDbInitializer initializer = new(events, idempotency, snapshots);

        if (initialize)
            await initializer.InitializeAsync();

        return new MongoContext { Database = database, Events = events, Idempotency = idempotency, Snapshots = snapshots, Initializer = initializer };
    }

    public async Task<List<string>> IndexNamesAsync<T>(IMongoCollection<T> collection)
        => (await (await collection.Indexes.ListAsync()).ToListAsync()).Select(i => i["name"].AsString).ToList();
}

public class MongoDbInitializerTests
{
    [MongoFact]
    public async Task InitializeAsync_ShouldCreateExpectedIndexes()
    {
        MongoContext ctx = await MongoContext.CreateAsync();

        Assert.Contains("UX_AggregateId_Version", await ctx.IndexNamesAsync(ctx.Events));
        Assert.Contains("IX_EventType_OccurredAt_AggregateId", await ctx.IndexNamesAsync(ctx.Events));
        Assert.Contains("UX_IdempotencyKey", await ctx.IndexNamesAsync(ctx.Idempotency));
        Assert.Contains("UX_Snapshot_AggregateType_Version", await ctx.IndexNamesAsync(ctx.Snapshots));
    }

    [MongoFact]
    public async Task InitializeAsync_ExecutedTwice_ShouldNotFail()
    {
        MongoContext ctx = await MongoContext.CreateAsync();

        await ctx.Initializer.InitializeAsync();

        Assert.Contains("UX_AggregateId_Version", await ctx.IndexNamesAsync(ctx.Events));
    }

    [MongoFact]
    public async Task UniqueIndexes_ShouldRejectDuplicatedAggregateVersion()
    {
        MongoContext ctx = await MongoContext.CreateAsync();
        RewardlyAccount account = RewardlyAccount.Create(Guid.NewGuid(), Guid.NewGuid());
        EventDocument document = EventMapper.ToDocument(account.GetUncommittedEvents().Single());

        await ctx.Events.InsertOneAsync(document);
        MongoWriteException ex = await Assert.ThrowsAsync<MongoWriteException>(() => ctx.Events.InsertOneAsync(EventMapper.ToDocument(account.GetUncommittedEvents().Single())));

        Assert.Equal(ServerErrorCategory.DuplicateKey, ex.WriteError.Category);
    }
}

public class MongoEventStoreTests
{
    private static RewardlyAccount AccountWithEvents(int credits)
    {
        RewardlyAccount account = RewardlyAccount.Create(Guid.NewGuid(), Guid.NewGuid());
        for (int i = 0; i < credits; i++)
            account.CreditPoint(10 + i, $"r{i}");
        return account;
    }

    [MongoFact]
    public async Task SaveAsync_ThenLoadAsync_ShouldPreserveEventsInVersionOrder()
    {
        MongoContext ctx = await MongoContext.CreateAsync();
        RewardlyAccount account = AccountWithEvents(3);

        await ctx.EventStore.SaveAsync(account.Id, 0, account.GetUncommittedEvents(), default);
        IReadOnlyCollection<IEvent> loaded = await ctx.EventStore.LoadAsync(account.Id, 0, default);

        Assert.Equal(new[] { 1, 2, 3, 4 }, loaded.Select(e => e.Version).ToArray());
        foreach ((IEvent original, IEvent restored) in account.GetUncommittedEvents().Zip(loaded))
        {
            Assert.Equal(original.GetType(), restored.GetType());
            Assert.Equal(original.EventId, restored.EventId);
            Assert.Equal(original.AggregateId, restored.AggregateId);
            Assert.Equal(original.OccurredAt, restored.OccurredAt, TimeSpan.FromMilliseconds(1));
        }

        PointsCredited credited = Assert.IsType<PointsCredited>(loaded.ElementAt(1));
        Assert.Equal(10, credited.Points);
        Assert.Equal("r0", credited.Reason);
    }

    [MongoFact]
    public async Task SaveAsync_WithEmptyCollection_ShouldNotPersistAnything()
    {
        MongoContext ctx = await MongoContext.CreateAsync();

        await ctx.EventStore.SaveAsync(Guid.NewGuid(), 0, Array.Empty<IEvent>(), default);

        Assert.Equal(0, await ctx.Events.CountDocumentsAsync(FilterDefinition<EventDocument>.Empty));
    }

    [MongoFact]
    public async Task LoadAsync_ShouldFilterByFromVersionAndAggregate()
    {
        MongoContext ctx = await MongoContext.CreateAsync();
        RewardlyAccount a = AccountWithEvents(4);
        RewardlyAccount b = AccountWithEvents(2);
        await ctx.EventStore.SaveAsync(a.Id, 0, a.GetUncommittedEvents(), default);
        await ctx.EventStore.SaveAsync(b.Id, 0, b.GetUncommittedEvents(), default);

        IReadOnlyCollection<IEvent> tail = await ctx.EventStore.LoadAsync(a.Id, 3, default);

        Assert.Equal(new[] { 4, 5 }, tail.Select(e => e.Version).ToArray());
        Assert.All(tail, e => Assert.Equal(a.Id, e.AggregateId));
        Assert.Empty(await ctx.EventStore.LoadAsync(Guid.NewGuid(), 0, default));
    }

    [MongoFact]
    public async Task SaveAsync_WithCorrectExpectedVersion_ShouldAppend()
    {
        MongoContext ctx = await MongoContext.CreateAsync();
        RewardlyAccount account = AccountWithEvents(1);
        await ctx.EventStore.SaveAsync(account.Id, 0, account.GetUncommittedEvents(), default);
        account.ClearUncommittedEvents();
        account.CreditPoint(5, "next");

        await ctx.EventStore.SaveAsync(account.Id, 2, account.GetUncommittedEvents(), default);

        Assert.Equal(3, (await ctx.EventStore.LoadAsync(account.Id, 0, default)).Count);
    }

    [MongoFact]
    public async Task SaveAsync_WithWrongExpectedVersion_ShouldThrowConcurrencyException()
    {
        MongoContext ctx = await MongoContext.CreateAsync();
        RewardlyAccount account = AccountWithEvents(1);
        await ctx.EventStore.SaveAsync(account.Id, 0, account.GetUncommittedEvents(), default);

        RewardlyAccount stale = RewardlyAccount.FromHistory(await ctx.EventStore.LoadAsync(account.Id, 0, default));
        stale.CreditPoint(1, "x");

        await Assert.ThrowsAsync<ConcurrencyException>(() => ctx.EventStore.SaveAsync(account.Id, 0, stale.GetUncommittedEvents(), default));
        await Assert.ThrowsAsync<ConcurrencyException>(() => ctx.EventStore.SaveAsync(Guid.NewGuid(), 5, stale.GetUncommittedEvents(), default));
        Assert.Equal(2, await ctx.Events.CountDocumentsAsync(e => e.AggregateId == account.Id));
    }

    [MongoFact]
    public async Task SaveAsync_WithCancelledToken_ShouldNotPersist()
    {
        MongoContext ctx = await MongoContext.CreateAsync();
        RewardlyAccount account = AccountWithEvents(1);
        using CancellationTokenSource cts = new();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ctx.EventStore.SaveAsync(account.Id, 0, account.GetUncommittedEvents(), cts.Token));

        Assert.Equal(0, await ctx.Events.CountDocumentsAsync(FilterDefinition<EventDocument>.Empty));
    }

    [MongoFact]
    public async Task LoadAsync_WithUnknownEventType_ShouldThrowExplicitError()
    {
        MongoContext ctx = await MongoContext.CreateAsync();
        Guid id = Guid.NewGuid();
        await ctx.Events.InsertOneAsync(new EventDocument(Guid.NewGuid(), "Mystery", "{}", 1, DateTime.UtcNow, id, new Dictionary<string, object>()));

        await Assert.ThrowsAsync<InvalidEventTypeException>(() => ctx.EventStore.LoadAsync(id, 0, default));
    }

    [MongoFact]
    public async Task SaveAsync_ConcurrentWritersWithSameExpectedVersion_ShouldPersistExactlyOneWriter()
    {
        MongoContext ctx = await MongoContext.CreateAsync();
        Guid id = Guid.NewGuid();
        Guid userId = Guid.NewGuid();

        Task<Exception?>[] writers = Enumerable.Range(0, 12).Select(async _ =>
        {
            RewardlyAccount account = RewardlyAccount.Create(id, userId);
            try
            {
                await ctx.EventStore.SaveAsync(id, 0, account.GetUncommittedEvents(), default);
                return null;
            }
            catch (Exception ex)
            {
                return ex;
            }
        }).ToArray();

        Exception?[] results = await Task.WhenAll(writers);

        Assert.Single(results, r => r is null);
        Assert.Equal(1, await ctx.Events.CountDocumentsAsync(e => e.AggregateId == id));
        // O índice único protege o histórico; as perdas devem ser ConcurrencyException (ou, numa corrida estrita, a violação de chave do Mongo)
        Assert.All(results.Where(r => r is not null), ex => Assert.True(ex is ConcurrencyException || ex is MongoBulkWriteException<EventDocument>, ex!.GetType().Name));
    }

    [MongoFact]
    public async Task FindAccountsWithPotentiallyExpiredPointsAsync_ShouldReturnDistinctAccountsAndPaginate()
    {
        MongoContext ctx = await MongoContext.CreateAsync();
        DateTime old = DateTime.UtcNow.AddDays(-100);
        List<Guid> expected = new();

        for (int i = 0; i < 5; i++)
        {
            RewardlyAccount account = AccountWithEvents(2);
            expected.Add(account.Id);
            foreach (IEvent e in account.GetUncommittedEvents())
            {
                EventDocument d = EventMapper.ToDocument(e);
                await ctx.Events.InsertOneAsync(new EventDocument(d.EventId, d.EventType, d.Payload, d.Version, old, d.AggregateId, d.Metadata));
            }
        }

        RewardlyAccount recent = AccountWithEvents(1);
        await ctx.EventStore.SaveAsync(recent.Id, 0, recent.GetUncommittedEvents(), default);

        DateTime cutoff = DateTime.UtcNow.AddDays(-90);
        List<Guid> page1 = (await ctx.EventStore.FindAccountsWithPotentiallyExpiredPointsAsync(cutoff, 3, 0, default)).ToList();
        List<Guid> page2 = (await ctx.EventStore.FindAccountsWithPotentiallyExpiredPointsAsync(cutoff, 3, 3, default)).ToList();

        Assert.Equal(3, page1.Count);
        Assert.Equal(2, page2.Count);
        Assert.Equal(expected.OrderBy(x => x), page1.Concat(page2).OrderBy(x => x));
        Assert.DoesNotContain(recent.Id, page1.Concat(page2));
    }
}

public class MongoSnapshotStoreTests
{
    private static Snapshot NewSnapshot(Guid? id = null, int version = 10, string type = "Rewardly.Account")
    {
        RewardlyAccount account = RewardlyAccount.Create(id ?? Guid.NewGuid(), Guid.NewGuid());
        account.CreditPoint(100, "a");
        account.CreditPoint(50, "b");
        account.DebitPoints(120, "c");
        return new Snapshot(account.Id, type, version, account.CreateSnapshotState(), DateTime.UtcNow);
    }

    [MongoFact]
    public async Task SaveAsync_ThenFindLatestAsync_ShouldRoundTripStateAndLotOrder()
    {
        MongoContext ctx = await MongoContext.CreateAsync();
        Snapshot snapshot = NewSnapshot();

        await ctx.SnapshotStore.SaveAsync(snapshot, default);
        Snapshot? found = await ctx.SnapshotStore.FindLatestAsync(snapshot.AggregateId, snapshot.AggregateType, default);

        Assert.NotNull(found);
        Assert.Equal(snapshot.Version, found!.Version);
        Assert.Equal(snapshot.State.UserId, found.State.UserId);
        Assert.Equal(snapshot.State.Balance, found.State.Balance);
        Assert.Equal(snapshot.State.Status, found.State.Status);
        Assert.Equal(snapshot.State.PointsLots.Select(l => (l.Id, l.Points, l.RemainingPoints)), found.State.PointsLots.Select(l => (l.Id, l.Points, l.RemainingPoints)));
    }

    [MongoFact]
    public async Task FindLatestAsync_ShouldReturnHighestVersionAndFilterByAggregateAndType()
    {
        MongoContext ctx = await MongoContext.CreateAsync();
        Guid id = Guid.NewGuid();
        await ctx.SnapshotStore.SaveAsync(NewSnapshot(id, 5), default);
        await ctx.SnapshotStore.SaveAsync(NewSnapshot(id, 20), default);
        await ctx.SnapshotStore.SaveAsync(NewSnapshot(id, 50, "Other.Type"), default);
        await ctx.SnapshotStore.SaveAsync(NewSnapshot(version: 99), default);

        Snapshot? latest = await ctx.SnapshotStore.FindLatestAsync(id, "Rewardly.Account", default);

        Assert.Equal(20, latest!.Version);
        Assert.Null(await ctx.SnapshotStore.FindLatestAsync(Guid.NewGuid(), "Rewardly.Account", default));
    }

    [MongoFact]
    public async Task SaveAsync_DuplicatedVersion_ShouldFailAndKeepOriginal()
    {
        MongoContext ctx = await MongoContext.CreateAsync();
        Snapshot first = NewSnapshot(version: 10);
        await ctx.SnapshotStore.SaveAsync(first, default);

        Snapshot duplicate = new(first.AggregateId, first.AggregateType, 10, NewSnapshot().State, DateTime.UtcNow);

        await Assert.ThrowsAsync<MongoWriteException>(() => ctx.SnapshotStore.SaveAsync(duplicate, default));
        Snapshot? stored = await ctx.SnapshotStore.FindLatestAsync(first.AggregateId, first.AggregateType, default);
        Assert.Equal(first.State.Balance, stored!.State.Balance);
        Assert.Equal(first.State.UserId, stored.State.UserId);
    }

    [MongoFact]
    public async Task FindLatestAsync_WithInvalidJson_ShouldThrow()
    {
        MongoContext ctx = await MongoContext.CreateAsync();
        Guid id = Guid.NewGuid();
        await ctx.Snapshots.InsertOneAsync(new SnapshotDocument(id, "T", 5, "{not json", DateTime.UtcNow));

        await Assert.ThrowsAsync<JsonException>(() => ctx.SnapshotStore.FindLatestAsync(id, "T", default));
    }

    [MongoFact]
    public async Task FindLatestAsync_WithUnknownProperty_ShouldBeRejected()
    {
        MongoContext ctx = await MongoContext.CreateAsync();
        Guid id = Guid.NewGuid();
        string json = "{\"userId\":\"" + Guid.NewGuid() + "\",\"balance\":1,\"status\":0,\"pointsLots\":[],\"extra\":1}";
        await ctx.Snapshots.InsertOneAsync(new SnapshotDocument(id, "T", 5, json, DateTime.UtcNow));

        await Assert.ThrowsAsync<JsonException>(() => ctx.SnapshotStore.FindLatestAsync(id, "T", default));
    }

    [MongoFact]
    public async Task FindLatestAsync_WithIncompatibleType_ShouldBeRejected()
    {
        MongoContext ctx = await MongoContext.CreateAsync();
        Guid id = Guid.NewGuid();
        string json = "{\"userId\":\"not-a-guid\",\"balance\":\"x\",\"status\":0,\"pointsLots\":[]}";
        await ctx.Snapshots.InsertOneAsync(new SnapshotDocument(id, "T", 5, json, DateTime.UtcNow));

        await Assert.ThrowsAsync<JsonException>(() => ctx.SnapshotStore.FindLatestAsync(id, "T", default));
    }

    [MongoFact]
    public async Task FindLatestAsync_WithInvalidVersion_ShouldThrow()
    {
        MongoContext ctx = await MongoContext.CreateAsync();
        Guid id = Guid.NewGuid();
        await ctx.Snapshots.InsertOneAsync(new SnapshotDocument(id, "T", 0, "{}", DateTime.UtcNow));

        await Assert.ThrowsAsync<InvalidOperationException>(() => ctx.SnapshotStore.FindLatestAsync(id, "T", default));
    }

    [MongoFact]
    public async Task SaveAsync_WithNull_ShouldThrow()
    {
        MongoContext ctx = await MongoContext.CreateAsync();

        await Assert.ThrowsAsync<ArgumentNullException>(() => ctx.SnapshotStore.SaveAsync(null!, default));
    }
}

public class MongoIdempotencyStoreTests
{
    [MongoFact]
    public async Task TryAcquireAsync_ShouldSucceedOnceAndPersistProcessingRecord()
    {
        MongoContext ctx = await MongoContext.CreateAsync();
        IdempotencyRecord record = new("key-1", "Cmd", "hash");

        Assert.True(await ctx.IdempotencyStore.TryAcquireAsync(record, default));
        Assert.False(await ctx.IdempotencyStore.TryAcquireAsync(new IdempotencyRecord("key-1", "Cmd", "other"), default));

        IdempotencyRecord? stored = await ctx.IdempotencyStore.FindAsync("key-1", default);
        Assert.NotNull(stored);
        Assert.Equal(IdempotencyStatus.Processing, stored!.Status);
        Assert.Equal("Cmd", stored.CommandType);
        Assert.Equal("hash", stored.RequestHash);
        Assert.Null(stored.Response);
    }

    [MongoFact]
    public async Task FindAsync_ForUnknownKey_ShouldReturnNull()
    {
        MongoContext ctx = await MongoContext.CreateAsync();

        Assert.Null(await ctx.IdempotencyStore.FindAsync("missing", default));
    }

    [MongoFact]
    public async Task CompleteAsync_ShouldStoreResponseOnlyWhileProcessing()
    {
        MongoContext ctx = await MongoContext.CreateAsync();
        IdempotencyRecord record = new("key-1", "Cmd", "hash");
        await ctx.IdempotencyStore.TryAcquireAsync(record, default);
        record.Complete("\"resp\"");

        await ctx.IdempotencyStore.CompleteAsync(record, default);

        IdempotencyRecord stored = (await ctx.IdempotencyStore.FindAsync("key-1", default))!;
        Assert.Equal(IdempotencyStatus.Completed, stored.Status);
        Assert.Equal("\"resp\"", stored.Response);
        Assert.NotNull(stored.CompletedAt);
        await Assert.ThrowsAsync<InvalidOperationException>(() => ctx.IdempotencyStore.CompleteAsync(record, default));
    }

    [MongoFact]
    public async Task CompleteAsync_ForMissingRecord_ShouldThrow()
    {
        MongoContext ctx = await MongoContext.CreateAsync();
        IdempotencyRecord record = new("ghost", "Cmd", "hash");
        record.Complete("{}");

        await Assert.ThrowsAsync<InvalidOperationException>(() => ctx.IdempotencyStore.CompleteAsync(record, default));
    }

    [MongoFact]
    public async Task ReleaseAsync_ShouldRemoveProcessingButKeepCompleted()
    {
        MongoContext ctx = await MongoContext.CreateAsync();
        IdempotencyRecord processing = new("processing", "Cmd", "h");
        IdempotencyRecord completed = new("completed", "Cmd", "h");
        await ctx.IdempotencyStore.TryAcquireAsync(processing, default);
        await ctx.IdempotencyStore.TryAcquireAsync(completed, default);
        completed.Complete("{}");
        await ctx.IdempotencyStore.CompleteAsync(completed, default);

        await ctx.IdempotencyStore.ReleaseAsync("processing", default);
        await ctx.IdempotencyStore.ReleaseAsync("completed", default);
        await ctx.IdempotencyStore.ReleaseAsync("never-existed", default);

        Assert.Null(await ctx.IdempotencyStore.FindAsync("processing", default));
        Assert.NotNull(await ctx.IdempotencyStore.FindAsync("completed", default));
    }

    [MongoFact]
    public async Task TryAcquireAsync_ConcurrentCallsWithSameKey_ShouldGrantExactlyOne()
    {
        MongoContext ctx = await MongoContext.CreateAsync();

        bool[] results = await Task.WhenAll(Enumerable.Range(0, 20)
            .Select(_ => ctx.IdempotencyStore.TryAcquireAsync(new IdempotencyRecord("same", "Cmd", "h"), default)));

        Assert.Single(results, r => r);
    }
}

public class RewardlyAccountRepositoryMongoTests
{
    private static async Task SeedAsync(MongoContext ctx, RewardlyAccount account)
    {
        await ctx.Repository.SaveAsync(account, default);
    }

    [MongoFact]
    public async Task SaveAsync_ThenFindOneAsync_ShouldRebuildEquivalentAggregate()
    {
        MongoContext ctx = await MongoContext.CreateAsync();
        RewardlyAccount account = RewardlyAccount.Create(Guid.NewGuid(), Guid.NewGuid());
        account.CreditPoint(100, "a");
        account.DebitPoints(30, "b");
        await SeedAsync(ctx, account);

        RewardlyAccount loaded = await ctx.Repository.FindOneAsync(account.Id, default);

        Assert.Empty(account.GetUncommittedEvents());
        Assert.Equal(3, loaded.Version);
        Assert.Equal(70, loaded.Balance.Value);
        Assert.Equal(account.UserId, loaded.UserId);
        Assert.Equal(new[] { 70 }, loaded.PointsLots.Select(l => l.RemainingPoints).ToArray());
    }

    [MongoFact]
    public async Task FindOneAsync_ForUnknownAggregate_ShouldThrowNotFound()
    {
        MongoContext ctx = await MongoContext.CreateAsync();

        await Assert.ThrowsAsync<AggregateNotFoundException>(() => ctx.Repository.FindOneAsync(Guid.NewGuid(), default));
    }

    [MongoFact]
    public async Task Snapshot_ShouldBeCreatedAtIntervalAndYieldSameStateAsFullReplay()
    {
        MongoContext ctx = await MongoContext.CreateAsync();
        RewardlyAccount account = RewardlyAccount.Create(Guid.NewGuid(), Guid.NewGuid());
        for (int i = 0; i < 99; i++)
            account.CreditPoint(i % 7 + 1, "c");
        await SeedAsync(ctx, account); // versão 100 => snapshot

        Snapshot? snapshot = await ctx.SnapshotStore.FindLatestAsync(account.Id, typeof(RewardlyAccount).FullName!, default);
        Assert.NotNull(snapshot);
        Assert.Equal(100, snapshot!.Version);

        RewardlyAccount tail = await ctx.Repository.FindOneAsync(account.Id, default);
        tail.CreditPoint(5, "after-snapshot");
        tail.DebitPoints(3, "after-snapshot");
        await SeedAsync(ctx, tail);

        RewardlyAccount viaSnapshot = await ctx.Repository.FindOneAsync(account.Id, default);
        RewardlyAccount fullReplay = RewardlyAccount.FromHistory(await ctx.EventStore.LoadAsync(account.Id, 0, default));

        Assert.Equal(102, viaSnapshot.Version);
        Assert.Equal(fullReplay.Balance.Value, viaSnapshot.Balance.Value);
        Assert.Equal(fullReplay.PointsLots.Select(l => (l.Id, l.RemainingPoints)), viaSnapshot.PointsLots.Select(l => (l.Id, l.RemainingPoints)));
    }

    [MongoFact]
    public async Task CorruptedSnapshot_ShouldFallbackToFullHistory()
    {
        MongoContext ctx = await MongoContext.CreateAsync();
        RewardlyAccount account = RewardlyAccount.Create(Guid.NewGuid(), Guid.NewGuid());
        account.CreditPoint(10, "a");
        await SeedAsync(ctx, account);
        await ctx.Snapshots.InsertOneAsync(new SnapshotDocument(account.Id, typeof(RewardlyAccount).FullName, 2, "{corrupted", DateTime.UtcNow));

        RewardlyAccount loaded = await ctx.Repository.FindOneAsync(account.Id, default);

        Assert.Equal(10, loaded.Balance.Value);
        Assert.Equal(2, loaded.Version);
    }

    [MongoFact]
    public async Task SaveAsync_WithStaleAggregate_ShouldThrowConcurrencyAndKeepUncommittedEvents()
    {
        MongoContext ctx = await MongoContext.CreateAsync();
        RewardlyAccount account = RewardlyAccount.Create(Guid.NewGuid(), Guid.NewGuid());
        await SeedAsync(ctx, account);
        RewardlyAccount first = await ctx.Repository.FindOneAsync(account.Id, default);
        RewardlyAccount second = await ctx.Repository.FindOneAsync(account.Id, default);
        first.CreditPoint(10, "first");
        second.CreditPoint(20, "second");
        await SeedAsync(ctx, first);

        await Assert.ThrowsAsync<ConcurrencyException>(() => ctx.Repository.SaveAsync(second, default));

        Assert.Single(second.GetUncommittedEvents());
        Assert.Equal(10, (await ctx.Repository.FindOneAsync(account.Id, default)).Balance.Value);
    }
}
