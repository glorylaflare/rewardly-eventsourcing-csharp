namespace Rewardly.Application.Projections.Handlers;

public class AccountCancelledProjectionHandler : IProjectionHandler<AccountCancelled>
{
    private readonly IRewardAccountRepository _repository;

    public AccountCancelledProjectionHandler(IRewardAccountRepository repository)
    {
        _repository = repository;
    }

    public async Task HandleAsync(AccountCancelled @event, CancellationToken cancellationToken)
    {
        RewardAccount? account = await _repository.FindByAggregateIdAsync(@event.AggregateId, cancellationToken);

        if (account is null)
            return;

        account.SetCancelledAccount(@event.OccurredAt);

        await _repository.UpdateAsync(account, cancellationToken);
    }
}
