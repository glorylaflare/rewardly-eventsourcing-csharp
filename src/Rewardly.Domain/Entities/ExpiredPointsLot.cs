namespace Rewardly.Domain.Entities;

public sealed class ExpiredPointsLot
{
    public Guid LotId { get; }
    public int Points { get; }
    
    public ExpiredPointsLot(Guid lotId, int points)
    {
        if (lotId == Guid.Empty)
            throw new ArgumentException("LotId cannot be empty.", nameof(lotId));

        if (points <= 0)
            throw new DomainException("Points must be greater than zero.", TransactionErrorCodes.InvalidPoints);

        LotId = lotId;
        Points = points;
    }
}
