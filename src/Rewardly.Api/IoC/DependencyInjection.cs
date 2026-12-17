using Rewardly.Api.Handlers;
using Rewardly.Api.Mapper;
using Rewardly.Infra.Config;

namespace Rewardly.Api.IoC;

public static class DependencyInjection
{
    public static IServiceCollection AddDependencies(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddApplication();
        services.AddInfrastructure(configuration);

        AddExceptionHandler(services);

        return services;
    }

    private static void AddExceptionHandler(IServiceCollection services)
    {
        services.AddExceptionHandler<GlobalExceptionHandler>();
        services.AddProblemDetails();
        services.AddSingleton<IExceptionMapper, ExceptionMapper>();
    }

    public static async Task UseMongoDbInitialize(this WebApplication app)
    {
        await using var scope = app.Services.CreateAsyncScope();
        MongoDbInitializer initializer = scope.ServiceProvider.GetRequiredService<MongoDbInitializer>();
        await initializer.InitializeAsync();
    }
}
