using Rewardly.Domain.Enums;

namespace Rewardly.Domain.Entities;

public sealed class Reward
{
    public Guid Id { get; }
    public string Name { get; }
    public string Description { get; }
    public int PointsCost { get; }
    public RewardCategoryType CategoryType { get; }
    public bool IsActive { get; private set; }

    public Reward(string name, string description, int pointsCost, RewardCategoryType categoryType)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentException.ThrowIfNullOrWhiteSpace(description);

        if (pointsCost <= 0)
            throw new DomainException("Points cost must be greater than zero.", RewardErrorCodes.InvalidPointsCost);

        Id = Guid.NewGuid();
        Name = name;
        Description = description;
        PointsCost = pointsCost;
        CategoryType = categoryType;
        IsActive = true;
    }

    public void Disable() 
        => IsActive = false;
}
