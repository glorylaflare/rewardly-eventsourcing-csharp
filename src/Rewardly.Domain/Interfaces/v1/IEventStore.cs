namespace Rewardly.Domain.Interfaces.v1;

/// <summary>
/// Define operações de persistência e recuperação de eventos em um armazenamento de eventos.
/// </summary>
public interface IEventStore
{
    /// <summary>
    /// Persiste os eventos não confirmados de um agregado, aplicando verificação de versão esperada.
    /// </summary>
    /// <param name="aggregateId">Identificador do agregado cujos eventos serão persistidos.</param>
    /// <param name="expectedVersion">Versão esperada do agregado para validação de concorrência.</param>
    /// <param name="uncommittedEvents">Eventos pendentes de persistência.</param>
    /// <param name="cancellationToken">Token para cancelamento cooperativo da operação assíncrona.</param>
    /// <returns>Tarefa assíncrona que representa a conclusão da persistência.</returns>
    Task SaveAsync(Guid aggregateId, int expectedVersion, IEnumerable<IEvent> uncommittedEvents, CancellationToken cancellationToken);

    /// <summary>
    /// Recupera o histórico completo de eventos associado a um agregado.
    /// </summary>
    /// <param name="aggregateId">Identificador do agregado a ser reconstituído.</param>
    /// <param name="fromVersion">A versão do agregado a partir da qual o carregamento de eventos é iniciado. Eventos com versão superior a este valor são retornados.</param>
    /// <param name="cancellationToken">Token para cancelamento cooperativo da operação assíncrona.</param>
    /// <returns>Coleção somente leitura com os eventos do agregado, em ordem de persistência.</returns>
    Task<IReadOnlyCollection<IEvent>> LoadAsync(Guid aggregateId, int fromVersion, CancellationToken cancellationToken);

    /// <summary>
    /// Recupera de forma assíncrona os identificadores de conta para contas que possam ter pontos expirados até a data de corte especificada.
    /// </summary>
    /// <remarks>Os resultados são paginados usando <paramref name="batchSize"/> e <paramref name="skip"/>.</remarks>
    /// <param name="expirationCutoff">A data e hora usadas como corte de expiração.</param>
    /// <param name="batchSize">O número máximo de identificadores de conta a serem retornados no lote atual.</param>
    /// <param name="skip">O número de contas correspondentes a serem ignoradas antes de retornar os resultados.</param>
    /// <param name="cancellationToken">Um token usado para cancelar a operação assíncrona.</param>
    /// <returns>Uma tarefa que representa a operação assíncrona e contém uma coleção somente leitura dos identificadores de conta correspondentes.</returns>
    Task<IReadOnlyCollection<Guid>> FindAccountsWithPotentiallyExpiredPointsAsync(DateTime expirationCutoff, int batchSize,int skip, CancellationToken cancellationToken);
}
