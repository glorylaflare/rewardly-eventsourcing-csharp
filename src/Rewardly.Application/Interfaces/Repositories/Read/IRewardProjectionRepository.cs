namespace Rewardly.Application.Interfaces.Repositories.Read;

/// <summary>
/// Fornece operações para atualizar as projeções de transações de recompensas.
/// </summary>
public interface IRewardProjectionRepository
{
    /// <summary>
    /// Aplica uma transação de recompensa e atualiza a projeção do saldo correspondente.
    /// </summary>
    /// <param name="transaction">Transação de recompensa a ser aplicada.</param>
    /// <param name="balanceChange">Valor a ser adicionado ou subtraído do saldo.</param>
    /// <param name="cancellationToken">Token para monitorar solicitações de cancelamento.</param>
    /// <returns>Uma tarefa que representa a operação assíncrona.</returns>
    Task ApplyTransactionAsync(RewardTransaction transaction, int balanceChange, CancellationToken cancellationToken);
}
