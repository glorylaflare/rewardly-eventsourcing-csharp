namespace Rewardly.Application.Projections.Handlers;

public class PointsCreditedProjectionHandler : IProjectionHandler<PointsCredited>
{
    private readonly IRewardProjectionRepository _projectionRepository;

    public PointsCreditedProjectionHandler(IRewardProjectionRepository projectionRepository)
    {
        _projectionRepository = projectionRepository;
    }

    public async Task HandleAsync(PointsCredited @event, CancellationToken cancellationToken)
    {
        RewardTransaction transaction = new RewardTransaction(@event.EventId, @event.AggregateId, TransactionType.Credit, @event.Points, @event.OccurredAt);
        
        await _projectionRepository.ApplyTransactionAsync(transaction, @event.Points, cancellationToken);
    }
}
