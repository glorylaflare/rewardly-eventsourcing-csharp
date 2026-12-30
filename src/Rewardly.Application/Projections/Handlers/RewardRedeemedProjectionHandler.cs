namespace Rewardly.Application.Projections.Handlers;

public class RewardRedeemedProjectionHandler : IProjectionHandler<RewardRedeemed>
{
    private readonly IRewardProjectionRepository _projectionRepository;

    public RewardRedeemedProjectionHandler(IRewardProjectionRepository projectionRepository)
    {
        _projectionRepository = projectionRepository;
    }

    public async Task HandleAsync(RewardRedeemed @event, CancellationToken cancellationToken)
    {
        RewardTransaction transaction = new RewardTransaction(@event.EventId, @event.AggregateId, TransactionType.Redemption, @event.Points, @event.OccurredAt);

        await _projectionRepository.ApplyTransactionAsync(transaction, -@event.Points, cancellationToken);
    }
}
