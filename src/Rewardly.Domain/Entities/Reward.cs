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
