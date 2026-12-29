namespace Rewardly.Domain.Snapshots;

public sealed record PointsLotSnapshotState(
    Guid Id, 
    int Points, 
    int RemainingPoints, 
    DateTime CreditedAt
);
