namespace Rewardly.Application.Interfaces.Services.v1;

/// <summary>
/// Fornece operações para reproduzir eventos de projeção para um agregado.
/// </summary>
public interface IProjectionReplayService
{
    /// <summary>
    /// Reproduz os eventos do agregado especificado.
    /// </summary>
    /// <param name="aggregateId">O identificador único do agregado a ser reproduzido.</param>
    /// <param name="cancellationToken">O token de cancelamento que pode ser usado para cancelar a operação de reprodução.</param>
    /// <returns>Uma tarefa que representa a operação assíncrona de reprodução.</returns>
    Task ReplayAsync(Guid aggregateId, CancellationToken cancellationToken);
}
