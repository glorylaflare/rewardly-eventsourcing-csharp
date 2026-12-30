using Dapper;
using Rewardly.Application.Interfaces.Repositories.Read;
using Rewardly.Application.ReadModels;
using Rewardly.Infra.Persistence.Connection;

namespace Rewardly.Infra.Persistence.Repositories.Read;

public class RewardAccountRepository : IRewardAccountRepository
{
    private readonly IDbConnectionFactory _connectionFactory;

    public RewardAccountRepository(IDbConnectionFactory connectionFactory)
    {
        _connectionFactory = connectionFactory;
    }

    public async Task AddAsync(RewardAccount account, CancellationToken cancellationToken)
    {
        const string sql = """
            INSERT INTO RewardAccounts (Id, UserId, Balance, Status, CreatedAt, UpdatedAt)
            SELECT @Id, @UserId, @Balance, @Status, @CreatedAt, @UpdatedAt
            WHERE NOT EXISTS
            (
                SELECT 1
                FROM RewardAccounts WITH (UPDLOCK, HOLDLOCK)
                WHERE Id = @Id
            );
            """;

        using var connection = _connectionFactory.CreateConnection();

        var command = new CommandDefinition(sql, account, cancellationToken: cancellationToken);

        await connection.ExecuteAsync(command);
    }

    public async Task<RewardAccount?> FindByUserIdAsync(Guid userId, CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT * FROM RewardAccounts
            WHERE UserId = @UserId;
            """;

        using var connection = _connectionFactory.CreateConnection();

        var command = new CommandDefinition(sql, new { UserId = userId }, cancellationToken: cancellationToken);

        return await connection.QuerySingleOrDefaultAsync<RewardAccount>(command);
    }

    public async Task<RewardAccount?> FindByAggregateIdAsync(Guid aggregateId, CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT * FROM RewardAccounts
            WHERE Id = @AggregateId;
            """;

        using var connection = _connectionFactory.CreateConnection();

        var command = new CommandDefinition(sql, new { AggregateId = aggregateId }, cancellationToken: cancellationToken);

        return await connection.QuerySingleOrDefaultAsync<RewardAccount>(command);
    }

    public async Task UpdateAsync(RewardAccount account, CancellationToken cancellationToken)
    {
        const string sql = """
            UPDATE RewardAccounts
            SET Balance = @Balance, Status = @Status, UpdatedAt = @UpdatedAt
            WHERE Id = @Id;
            """;

        using var connection = _connectionFactory.CreateConnection();

        var command = new CommandDefinition(sql, account, cancellationToken: cancellationToken);

        int affectedRows = await connection.ExecuteAsync(command);

        if (affectedRows == 0)
            throw new InvalidOperationException($"Reward account '{account.Id}' was not found in the read model.");
    }
}
