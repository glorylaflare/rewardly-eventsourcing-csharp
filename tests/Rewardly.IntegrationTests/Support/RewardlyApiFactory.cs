using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using MongoDB.Driver;
using NSubstitute;
using Rewardly.Application.Interfaces.Persistence;
using Rewardly.Application.Interfaces.Repositories.Read;
using Rewardly.Domain.Interfaces.v1;
using Rewardly.Infra.Config;
using Rewardly.Infra.Mapper;
using Rewardly.Infra.Persistence;
using Rewardly.Infra.Persistence.Connection;
using Rewardly.Infra.Persistence.Documents;
using System.Net.Http.Json;
using System.Text.Json;

namespace Rewardly.IntegrationTests.Support;

/// <summary>
/// Hospeda a API real. Sem connection string usa stores em memória; com MongoDB real mantém event store,
/// snapshots e idempotência reais. O read model (SQL Server) é sempre em memória.
/// </summary>
public sealed class RewardlyApiFactory : WebApplicationFactory<Program>
{
    private readonly string? _mongoConnectionString;
    private readonly string _databaseName = "rewardly_" + Guid.NewGuid().ToString("N");

    public InMemoryEventStore EventStore { get; } = new();
    public InMemorySnapshotStore SnapshotStore { get; } = new();
    public InMemoryIdempotencyStore IdempotencyStore { get; } = new();
    public InMemoryRewardAccountRepository ReadAccounts { get; } = new();
    public InMemoryRewardTransactionRepository ReadTransactions { get; } = new();

    public string DatabaseName => _databaseName;

    public RewardlyApiFactory() : this(null, true) { }

    public static RewardlyApiFactory WithMongo(string connectionString) => new(connectionString, true);

    private RewardlyApiFactory(string? mongoConnectionString, bool _)
    {
        _mongoConnectionString = mongoConnectionString;
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");

        builder.ConfigureAppConfiguration((_, configuration) =>
        {
            configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["MongoDbSettings:ConnectionString"] = _mongoConnectionString ?? "mongodb://localhost:27017",
                ["MongoDbSettings:DatabaseName"] = _databaseName,
                ["MongoDbSettings:EventCollectionName"] = "Events",
                ["MongoDbSettings:IdempotencyCollectionName"] = "Idempotency",
                ["MongoDbSettings:SnapshotCollectionName"] = "Snapshot",
                ["ConnectionStrings:SqlServer"] = "Server=not-used"
            });
        });

        builder.ConfigureServices(services =>
        {
            services.RemoveAll<IHostedService>();

            services.RemoveAll<IDbConnectionFactory>();
            services.AddSingleton(Substitute.For<IDbConnectionFactory>());
            services.Replace(ServiceDescriptor.Singleton<IRewardAccountRepository>(ReadAccounts));
            services.Replace(ServiceDescriptor.Singleton<IRewardTransactionRepository>(ReadTransactions));
            services.Replace(ServiceDescriptor.Singleton<IRewardProjectionRepository>(new InMemoryRewardProjectionRepository(ReadAccounts, ReadTransactions)));

            if (_mongoConnectionString is not null)
                return;

            services.Replace(ServiceDescriptor.Singleton<IEventStore>(EventStore));
            services.Replace(ServiceDescriptor.Singleton<ISnapshotStore>(SnapshotStore));
            services.Replace(ServiceDescriptor.Singleton<IIdempotencyStore>(IdempotencyStore));
            services.Replace(ServiceDescriptor.Singleton(CreateNoOpInitializer()));
        });
    }

    private static MongoDbInitializer CreateNoOpInitializer()
    {
        IMongoCollection<EventDocument> events = Substitute.For<IMongoCollection<EventDocument>>();
        IMongoCollection<IdempotencyDocument> idempotency = Substitute.For<IMongoCollection<IdempotencyDocument>>();
        IMongoCollection<SnapshotDocument> snapshots = Substitute.For<IMongoCollection<SnapshotDocument>>();

        IMongoIndexManager<EventDocument> eventIndexes = Substitute.For<IMongoIndexManager<EventDocument>>();
        eventIndexes.CreateManyAsync(Arg.Any<IEnumerable<CreateIndexModel<EventDocument>>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IEnumerable<string>>(Array.Empty<string>()));
        events.Indexes.Returns(eventIndexes);

        IMongoIndexManager<IdempotencyDocument> idempotencyIndexes = Substitute.For<IMongoIndexManager<IdempotencyDocument>>();
        idempotencyIndexes.CreateOneAsync(Arg.Any<CreateIndexModel<IdempotencyDocument>>(), Arg.Any<CreateOneIndexOptions>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult("ok"));
        idempotency.Indexes.Returns(idempotencyIndexes);

        IMongoIndexManager<SnapshotDocument> snapshotIndexes = Substitute.For<IMongoIndexManager<SnapshotDocument>>();
        snapshotIndexes.CreateOneAsync(Arg.Any<CreateIndexModel<SnapshotDocument>>(), Arg.Any<CreateOneIndexOptions>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult("ok"));
        snapshots.Indexes.Returns(snapshotIndexes);

        return new MongoDbInitializer(events, idempotency, snapshots);
    }

    /// <summary>Persiste eventos já gerados pelo domínio com datas de ocorrência controladas (o relógio do domínio não é injetável).</summary>
    public async Task SeedBackdatedAsync(IEnumerable<IEvent> events, Func<IEvent, DateTime> occurredAt)
    {
        List<EventDocument> documents = events
            .Select(e => (Event: e, Document: EventMapper.ToDocument(e)))
            .Select(x => new EventDocument(x.Document.EventId, x.Document.EventType, x.Document.Payload, x.Document.Version, occurredAt(x.Event), x.Document.AggregateId, x.Document.Metadata))
            .ToList();

        if (_mongoConnectionString is null)
            EventStore.AddRaw(documents);
        else
            await Services.GetRequiredService<IMongoCollection<EventDocument>>().InsertManyAsync(documents);
    }

    public T Resolve<T>(Func<IServiceProvider, T> selector)
    {
        using IServiceScope scope = Services.CreateScope();
        return selector(scope.ServiceProvider);
    }

    public async Task<T> ResolveAsync<T>(Func<IServiceProvider, Task<T>> selector)
    {
        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        return await selector(scope.ServiceProvider);
    }
}

public static class HttpExtensions
{
    public const string Base = "/api/v1/rewardly";

    /// <summary>
    /// Envia o comando espelhando a chave também no corpo: os commands são records com IdempotencyKey não anulável,
    /// o que torna o campo obrigatório no model binding mesmo que o controller o sobrescreva com o header.
    /// </summary>
    public static Task<HttpResponseMessage> PostCommandAsync(this HttpClient client, string route, object body, string? idempotencyKey)
    {
        Dictionary<string, object?> payload = JsonSerializer.SerializeToElement(body)
            .EnumerateObject()
            .ToDictionary(p => p.Name, p => (object?)p.Value);
        payload["idempotencyKey"] = idempotencyKey ?? "body-key";

        return client.PostRawAsync(route, payload, idempotencyKey);
    }

    public static Task<HttpResponseMessage> PostRawAsync(this HttpClient client, string route, object body, string? idempotencyKey)
    {
        HttpRequestMessage request = new(HttpMethod.Post, $"{Base}/{route}")
        {
            Content = JsonContent.Create(body)
        };

        if (idempotencyKey is not null)
            request.Headers.Add("Idempotency-Key", idempotencyKey);

        return client.SendAsync(request);
    }

    public static async Task<JsonElement> ReadJsonAsync(this HttpResponseMessage response)
        => JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.Clone();

    public static string NewKey() => Guid.NewGuid().ToString("N");
}
