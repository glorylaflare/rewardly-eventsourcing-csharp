namespace Rewardly.Domain.Entities;

public sealed class PointsLot
{
    public Guid Id { get; }
    public int Points { get; }
    public int RemainingPoints { get; private set; }
    public DateTime CreditedAt { get; }
    
    public DateTime ExpiresAt => CreditedAt.AddDays(90);

    public PointsLot(Guid id, int points, DateTime creditedAt)
    {
        if (id == Guid.Empty)
            throw new ArgumentException("Id cannot be empty.", nameof(id));

        if (points <= 0)
            throw new DomainException("Points must be greater than zero.", TransactionErrorCodes.InvalidPoints);

        Id = id;
        Points = points;
        RemainingPoints = points;
        CreditedAt = creditedAt;
    }

    public void Consume(int points)
    {
        if (points <= 0 || points > RemainingPoints)
            throw new DomainException("Remaining Points cannot be negative", TransactionErrorCodes.InsufficientPoints);

        RemainingPoints -= points;
    }

    public static PointsLot Restore(Guid id, int points, int remainingPoints, DateTime creditedAt)
    {
        if (id == Guid.Empty)
            throw new ArgumentException("Id cannot be empty.", nameof(id));

        if (points <= 0)
            throw new DomainException("Points must be greater than zero.", TransactionErrorCodes.InvalidPoints);

        if (remainingPoints < 0 || remainingPoints > points)
            throw new DomainException("Invalid remaining points.", AggregateErrorCodes.AggregateStateInconsistent);

        return new PointsLot(id, points, creditedAt)
        {
            RemainingPoints = remainingPoints
        };
    }
}
