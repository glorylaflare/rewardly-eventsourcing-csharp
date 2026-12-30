using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using MongoDB.Driver;
using Rewardly.Application.Interfaces.Persistence;
using Rewardly.Application.Interfaces.Repositories.Read;
using Rewardly.Domain.Aggregates;
using Rewardly.Domain.Interfaces.v1;
using Rewardly.Infra.BackgroundServices;
using Rewardly.Infra.Config;
using Rewardly.Infra.Persistence;
using Rewardly.Infra.Persistence.Connection;
using Rewardly.Infra.Persistence.Documents;
using Rewardly.Infra.Persistence.Repositories.Read;
using Rewardly.Infra.Persistence.Repositories.Write;

namespace Rewardly.Infra.IoC;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddHostedService<PointsExpirationBackgroundService>();

        AddRepositories(services);
        AddMongoDriver(services, configuration);

        return services;
    }

    private static void AddRepositories(IServiceCollection services)
    {
        services.AddSingleton<IDbConnectionFactory, SqlConnectionFactory>();

        services.AddScoped<IEventStore, MongoEventStore>();
        services.AddScoped<IIdempotencyStore, MongoIdempotencyStore>();
        services.AddScoped<ISnapshotStore, MongoSnapshotStore>();

        services.AddScoped<IRepository<RewardlyAccount>, RewardlyAccountRepository>();
        services.AddScoped<IRewardAccountRepository, RewardAccountRepository>();
        services.AddScoped<IRewardTransactionRepository, RewardTransactionRepository>();
        services.AddScoped<IRewardProjectionRepository, RewardProjectionRepository>();
    }

    private static void AddMongoDriver(IServiceCollection services, IConfiguration configuration)
    {
        MongoSerialization.Configure();

        services.Configure<MongoDbSettings>(configuration.GetSection(MongoDbSettings.SectionName));

        services.AddSingleton<IMongoClient>(serviceProvider =>
        {
            MongoDbSettings settings = serviceProvider
                .GetRequiredService<IOptions<MongoDbSettings>>()
                .Value;

            return new MongoClient(settings.ConnectionString);
        });

        services.AddSingleton(serviceProvider =>
        {
            IMongoClient client = serviceProvider.GetRequiredService<IMongoClient>();

            MongoDbSettings settings = serviceProvider
                .GetRequiredService<IOptions<MongoDbSettings>>()
                .Value;

            return client.GetDatabase(settings.DatabaseName);
        });

        services.AddSingleton(serviceProvider =>
        {
            IMongoDatabase database = serviceProvider.GetRequiredService<IMongoDatabase>();

            MongoDbSettings settings = serviceProvider
                .GetRequiredService<IOptions<MongoDbSettings>>()
                .Value;

            return database.GetCollection<EventDocument>(settings.EventCollectionName);
        });

        services.AddSingleton(serviceProvider =>
        {
            IMongoDatabase database = serviceProvider.GetRequiredService<IMongoDatabase>();

            MongoDbSettings settings = serviceProvider
                .GetRequiredService<IOptions<MongoDbSettings>>()
                .Value;

            return database.GetCollection<IdempotencyDocument>(settings.IdempotencyCollectionName);
        });

        services.AddSingleton(serviceProvider =>
        {
            IMongoDatabase database = serviceProvider.GetRequiredService<IMongoDatabase>();

            MongoDbSettings settings = serviceProvider
                .GetRequiredService<IOptions<MongoDbSettings>>()
                .Value;

            return database.GetCollection<SnapshotDocument>(settings.SnapshotCollectionName);
        });

        services.AddSingleton<MongoDbInitializer>();
    }
}
