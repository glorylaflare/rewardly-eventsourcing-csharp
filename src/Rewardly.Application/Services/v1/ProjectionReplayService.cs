namespace Rewardly.Application.Services.v1;

internal class ProjectionReplayService : IProjectionReplayService
{
    private readonly IEventStore _eventStore;
    private readonly IProjectionDispatcher _projectionDispatcher;

    public ProjectionReplayService(IEventStore eventStore, IProjectionDispatcher projectionDispatcher)
    {
        _eventStore = eventStore;
        _projectionDispatcher = projectionDispatcher;
    }

    public async Task ReplayAsync(Guid aggregateId, CancellationToken cancellationToken)
    {
        IReadOnlyCollection<IEvent> events = await _eventStore.LoadAsync(aggregateId, 0, cancellationToken);

        if (events.Count == 0)
            return;

        await _projectionDispatcher.DispatchAsync(events, cancellationToken);
    }
}
