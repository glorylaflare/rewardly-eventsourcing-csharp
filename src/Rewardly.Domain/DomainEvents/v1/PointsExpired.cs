using Rewardly.Domain.Entities;

namespace Rewardly.Domain.DomainEvents.v1;

public sealed class PointsExpired : DomainEvent
{
    public IReadOnlyCollection<ExpiredPointsLot> ExpiredLots { get; }
    
    public int Points => ExpiredLots.Sum(e => e.Points);

    [JsonConstructor]
    public PointsExpired(Guid aggregateId, IReadOnlyCollection<ExpiredPointsLot> expiredLots)
        : base(aggregateId)
    {
        if (expiredLots is null || expiredLots.Count == 0)
            throw new ArgumentException("At least one expired lot is required.", nameof(expiredLots));

        if (expiredLots.GroupBy(e => e.LotId).Any(group => group.Count() > 1))
            throw new ArgumentException("Duplicate lots are not allowed.");

        ExpiredLots = expiredLots;
    }
}
