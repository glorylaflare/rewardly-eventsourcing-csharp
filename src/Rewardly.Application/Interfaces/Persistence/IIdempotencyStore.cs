using Rewardly.Domain.Entities;

namespace Rewardly.Application.Interfaces.Persistence;

/// <summary>
/// Define operações para armazenar e recuperar registros de idempotência.
/// </summary>
public interface IIdempotencyStore
{
    /// <summary>
    /// Tenta adquirir um registro de idempotência.
    /// </summary>
    /// <param name="record">O registro de idempotência a ser adquirido.</param>
    /// <param name="cancellationToken">Um token de cancelamento que pode ser usado para cancelar a tentativa de aquisição.</param>
    /// <returns><see langword="true"/> se o registro de idempotência foi adquirido; caso contrário, <see langword="false"/>.</returns>
    Task<bool> TryAcquireAsync(IdempotencyRecord record, CancellationToken cancellationToken);

    /// <summary>
    /// Localiza um registro de idempotência por sua chave de idempotência.
    /// </summary>
    /// <param name="idempotencyKey">A chave única usada para identificar o registro de idempotência.</param>
    /// <param name="cancellationToken">O token usado para cancelar a operação de busca.</param>
    /// <returns>O registro de idempotência correspondente, ou <see langword="null"/> quando nenhum registro existir.</returns>
    Task<IdempotencyRecord?> FindAsync(string idempotencyKey, CancellationToken cancellationToken);

    /// <summary>
    /// Conclui o registro de idempotência especificado.
    /// </summary>
    /// <param name="record">O registro de idempotência a ser concluído.</param>
    /// <param name="cancellationToken">Um token para cancelar a operação assíncrona.</param>
    /// <returns>Uma tarefa que representa a operação assíncrona de conclusão.</returns>
    Task CompleteAsync(IdempotencyRecord record, CancellationToken cancellationToken);

    /// <summary>
    /// Libera uma chave de idempotência.
    /// </summary>
    /// <param name="IdempotencyKey">A chave de idempotência a ser liberada.</param>
    /// <param name="cancellationToken">Um token de cancelamento que pode ser usado para cancelar a operação.</param>
    /// <returns>Uma tarefa que representa a operação assíncrona.</returns>
    Task ReleaseAsync(string IdempotencyKey, CancellationToken cancellationToken);
}