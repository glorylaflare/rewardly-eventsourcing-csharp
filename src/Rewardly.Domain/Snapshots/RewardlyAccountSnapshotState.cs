using Rewardly.Domain.Enums;

namespace Rewardly.Domain.Snapshots;

public sealed record RewardlyAccountSnapshotState(
    Guid UserId,
    int Balance,
    AccountStatus Status,
    IReadOnlyCollection<PointsLotSnapshotState> PointsLots
);
