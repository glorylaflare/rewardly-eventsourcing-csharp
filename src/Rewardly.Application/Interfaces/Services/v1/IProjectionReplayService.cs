namespace Rewardly.Application.Interfaces.Services.v1;

/// <summary>
/// Provides operations for replaying projection events for an aggregate.
/// </summary>
public interface IProjectionReplayService
{
    /// <summary>
    /// Replays the events for the specified aggregate.
    /// </summary>
    /// <param name="aggregateId">The unique identifier of the aggregate to replay.</param>
    /// <param name="cancellationToken">The cancellation token that can be used to cancel the replay operation.</param>
    /// <returns>A task that represents the asynchronous replay operation.</returns>
    Task ReplayAsync(Guid aggregateId, CancellationToken cancellationToken);
}
