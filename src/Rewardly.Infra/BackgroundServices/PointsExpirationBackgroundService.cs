using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Rewardly.Application.Interfaces.Services.v1;
using Rewardly.Domain.Interfaces.v1;

namespace Rewardly.Infra.BackgroundServices;

public class PointsExpirationBackgroundService : BackgroundService
{
    private const int BatchSize = 100;
    private static readonly TimeSpan ExecutionInterval = TimeSpan.FromHours(24);

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<PointsExpirationBackgroundService> _logger;

    public PointsExpirationBackgroundService(IServiceScopeFactory scopeFactory, ILogger<PointsExpirationBackgroundService> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(ExecutionInterval);

        try
        {
            do
            {
                await ProcessExpirationAsync(stoppingToken);

            } while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            _logger.LogInformation("O serviço de processamento de pontos expirados está parando.");
        }
    }

    private async Task ProcessExpirationAsync(CancellationToken cancellationToken)
    {
        using var scope = _scopeFactory.CreateScope();

        var eventStore = scope.ServiceProvider.GetRequiredService<IEventStore>();
        var accountService = scope.ServiceProvider.GetRequiredService<IRewardlyAccountService>();

        var expirationCutoff = DateTime.UtcNow.AddDays(-90);
        int skip = 0;
        int processed = 0;
        int failed = 0;
        var stopwatch = System.Diagnostics.Stopwatch.StartNew();

        _logger.LogInformation("Iniciando o processamento de expiração de pontos. Corte: {ExpirationCutoff:o}", expirationCutoff);

        while (!cancellationToken.IsCancellationRequested)
        {
            IReadOnlyCollection<Guid>? aggregateIds = await eventStore.FindAccountsWithPotentiallyExpiredPointsAsync(expirationCutoff, BatchSize, skip, cancellationToken);

            if (aggregateIds.Count == 0)
                break;

            foreach ( Guid aggregateId in aggregateIds )
            {
                try
                {
                    await accountService.ExpirePointsAsync(aggregateId, cancellationToken);
                    processed++;
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    failed++;
                    _logger.LogError(ex, "Falha ao expirar os pontos para a conta {AggregateId}.", aggregateId);
                }
            }

            skip += BatchSize;

            if (aggregateIds.Count < BatchSize)
                break;
        }

        _logger.LogInformation(
            "Processamento de expiração de pontos finalizado em {Elapsed} ms. Contas processadas: {Processed}, falhas: {Failed}",
            stopwatch.ElapsedMilliseconds, processed, failed);
    }
}
