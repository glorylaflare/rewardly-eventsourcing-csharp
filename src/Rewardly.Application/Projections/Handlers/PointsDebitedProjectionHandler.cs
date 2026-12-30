namespace Rewardly.Application.Projections.Handlers;

public class PointsDebitedProjectionHandler : IProjectionHandler<PointsDebited>
{
    private readonly IRewardProjectionRepository _projectionRepository;

    public PointsDebitedProjectionHandler(IRewardProjectionRepository projectionRepository)
    {
        _projectionRepository = projectionRepository;
    }

    public async Task HandleAsync(PointsDebited @event, CancellationToken cancellationToken)
    {
        RewardTransaction transaction = new RewardTransaction(@event.EventId, @event.AggregateId, TransactionType.Debit, @event.Points, @event.OccurredAt);
        
        await _projectionRepository.ApplyTransactionAsync(transaction, -@event.Points, cancellationToken);
    }
}
