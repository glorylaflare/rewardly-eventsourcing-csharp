namespace Rewardly.Application.Interfaces.Bus.Command;

/// <summary>
/// Define um comando com suporte a idempotência que identifica execuções repetidas de comandos.
/// </summary>
/// <typeparam name="TResponse">O tipo da resposta retornada pelo comando.</typeparam>
public interface IIdempotencyCommand<out TResponse> : ICommand<TResponse>
{
    /// <summary>
    /// Obtém a chave usada para identificar execuções duplicadas do comando.
    /// </summary>
    string IdempotencyKey { get; }
}
