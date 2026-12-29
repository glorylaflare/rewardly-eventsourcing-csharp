using Rewardly.Domain.Entities;

namespace Rewardly.Domain.Interfaces.v1;

/// <summary>
/// Provides persistence operations for aggregate snapshots.
/// </summary>
public interface ISnapshotStore
{
    /// <summary>
    /// Recupera o snapshot mais recente para o agregado especificado.
    /// </summary>
    /// <param name="aggregateId">O identificador do agregado cujo snapshot está sendo recuperado.</param>
    /// <param name="aggregateType">O tipo do agregado.</param>
    /// <param name="cancellationToken">Token usado para cancelar a operação assíncrona.</param>
    /// <returns>O snapshot mais recente, ou null se não existir nenhum snapshot para o agregado.</returns>
    Task<Snapshot?> FindLatestAsync(Guid aggregateId, string aggregateType, CancellationToken cancellationToken);

    /// <summary>
    /// Persiste um snapshot de agregado.
    /// </summary>
    /// <param name="snapshot">O snapshot contendo o estado e a versão do agregado.</param>
    /// <param name="cancellationToken">Token usado para cancelar a operação assíncrona.</param>
    Task SaveAsync(Snapshot snapshot, CancellationToken cancellationToken);
}