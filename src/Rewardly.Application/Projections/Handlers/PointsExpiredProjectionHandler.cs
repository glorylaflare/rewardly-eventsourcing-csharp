namespace Rewardly.Application.Projections.Handlers;

public class PointsExpiredProjectionHandler : IProjectionHandler<PointsExpired>
{
    private readonly IRewardProjectionRepository _projectionRepository;

    public PointsExpiredProjectionHandler(IRewardProjectionRepository projectionRepository)
    {
        _projectionRepository = projectionRepository;
    }

    public async Task HandleAsync(PointsExpired @event, CancellationToken cancellationToken)
    {
        RewardTransaction transaction = new RewardTransaction(@event.EventId, @event.AggregateId, TransactionType.Expiration, @event.Points, @event.OccurredAt);

        await _projectionRepository.ApplyTransactionAsync(transaction, -@event.Points, cancellationToken);
    }
}
