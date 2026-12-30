using Dapper;
using Rewardly.Application.Interfaces.Repositories.Read;
using Rewardly.Application.ReadModels;
using Rewardly.Infra.Persistence.Connection;

namespace Rewardly.Infra.Persistence.Repositories.Read;

public class RewardProjectionRepository : IRewardProjectionRepository
{
    private readonly IDbConnectionFactory _connectionFactory;

    public RewardProjectionRepository(IDbConnectionFactory connectionFactory)
    {
        _connectionFactory = connectionFactory;
    }

    public async Task ApplyTransactionAsync(RewardTransaction transaction, int balanceChange, CancellationToken cancellationToken)
    {
        const string insertSql = """
            INSERT INTO RewardTransactions (Id, AccountId, Type, Points, OccurredAt)
            SELECT @Id, @AccountId, @Type, @Points, @OccurredAt
            WHERE NOT EXISTS (
                SELECT 1
                FROM RewardTransactions WITH (UPDLOCK, HOLDLOCK)
                WHERE Id = @Id
            );
            """;

        const string updateSql = """
            UPDATE RewardAccounts
            SET Balance = Balance + @BalanceChange,
                UpdatedAt = @OccurredAt
            WHERE Id = @AccountId;
            """;

        using var connection = _connectionFactory.CreateConnection();

        connection.Open();

        using var sqlTransaction = connection.BeginTransaction();

        var insertCommand = new CommandDefinition(
            insertSql,
            transaction,
            sqlTransaction,
            cancellationToken: cancellationToken);

        int insertedRows = await connection.ExecuteAsync(insertCommand);

        if (insertedRows == 0)
        {
            sqlTransaction.Commit();
            return;
        }

        var updateCommand = new CommandDefinition(
            updateSql,
            new
            {
                transaction.AccountId,
                BalanceChange = balanceChange,
                transaction.OccurredAt
            },
            sqlTransaction,
            cancellationToken: cancellationToken);

        int updatedRows = await connection.ExecuteAsync(updateCommand);

        if (updatedRows == 0)
            throw new InvalidOperationException($"Reward account '{transaction.AccountId}' was not found.");

        sqlTransaction.Commit();
    }
}
