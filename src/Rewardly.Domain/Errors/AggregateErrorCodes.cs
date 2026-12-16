namespace Rewardly.Domain.Errors;

public static class AggregateErrorCodes
{
    public const string AggregateNotFound = "AGGREGATE_NOT_FOUND";
    public const string AggregateVersionConflict = "AGGREGATE_VERSION_CONFLICT";
    public const string AggregateStateInconsistent = "AGGREGATE_STATE_INCONSISTENT";
}
