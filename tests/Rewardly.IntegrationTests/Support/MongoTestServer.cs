using MongoDB.Driver;
using Testcontainers.MongoDb;

namespace Rewardly.IntegrationTests.Support;

/// <summary>
/// Fornece um MongoDB real. Usa REWARDLY_TEST_MONGO (connection string) quando definido; caso contrário sobe um
/// container descartável via Testcontainers. Cada teste deve usar um banco próprio (nome único).
/// </summary>
public static class MongoTestServer
{
    public const string EnvironmentVariable = "REWARDLY_TEST_MONGO";

    private static readonly Lazy<Task<string>> ConnectionString = new(StartAsync);

    public static bool IsAvailable
        => !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(EnvironmentVariable))
           || !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("DOCKER_HOST"))
           || File.Exists("/var/run/docker.sock")
           || File.Exists(@"\\.\pipe\docker_engine");

    public static Task<string> GetConnectionStringAsync() => ConnectionString.Value;

    public static async Task<IMongoDatabase> CreateDatabaseAsync()
    {
        MongoClient client = new(await GetConnectionStringAsync());
        return client.GetDatabase("rewardly_" + Guid.NewGuid().ToString("N"));
    }

    private static async Task<string> StartAsync()
    {
        string? fromEnvironment = Environment.GetEnvironmentVariable(EnvironmentVariable);

        if (!string.IsNullOrWhiteSpace(fromEnvironment))
            return fromEnvironment;

        MongoDbContainer container = new MongoDbBuilder().WithImage("mongo:7.0").Build();
        await container.StartAsync();
        return container.GetConnectionString();
    }
}

/// <summary>Teste que exige MongoDB real; é ignorado (com motivo explícito) quando não há Docker nem REWARDLY_TEST_MONGO.</summary>
public sealed class MongoFactAttribute : FactAttribute
{
    public MongoFactAttribute()
    {
        if (!MongoTestServer.IsAvailable)
            Skip = "MongoDB indisponível: defina REWARDLY_TEST_MONGO ou disponibilize o Docker para o Testcontainers.";
    }
}
