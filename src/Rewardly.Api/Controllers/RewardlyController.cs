
using Rewardly.Application.Commands.v1.BlockAccount;
using Rewardly.Application.Commands.v1.CancelAccount;
using Rewardly.Application.Commands.v1.CreditPoints;
using Rewardly.Application.Commands.v1.DebitPoints;
using Rewardly.Application.Commands.v1.RedeemReward;
using Rewardly.Application.Interfaces.Bus.Command;
using Rewardly.Application.Interfaces.Bus.Query;
using Rewardly.Application.Queries.v1.GetAccount;
using Rewardly.Application.Queries.v1.GetBalance;
using Rewardly.Application.Queries.v1.GetTransactions;
using Rewardly.Domain.Interfaces.v1;
using System.ComponentModel.DataAnnotations;
using System.Net;

namespace Rewardly.Api.Controllers;

/// <summary>
/// Disponibiliza os endpoints para gerenciamento de contas,
/// saldo e transações do programa de fidelidade Rewardly.
/// </summary>
[ApiController]
[Route("api/v1/rewardly")]
public class RewardlyController : ApiControllerBase
{
    private readonly ICommandBus _commandBus;
    private readonly IQueryBus _queryBus;

    public RewardlyController(
        ICommandBus commandBus,
        INotification notification,
        IQueryBus queryBus) : base(notification)
    {
        _commandBus = commandBus;
        _queryBus = queryBus;
    }

    /// <summary>
    /// Cria uma nova conta no programa de fidelidade.
    /// </summary>
    /// <param name="command">Dados necessários para criação da conta.</param>
    /// <param name="idempotencyKey">
    /// Chave utilizada para garantir que a mesma operação
    /// não seja executada mais de uma vez.
    /// </param>
    /// <param name="cancellationToken">Token de cancelamento da requisição.</param>
    /// <returns>Resultado da operação de criação da conta.</returns>
    /// <response code="201">Conta criada com sucesso.</response>
    /// <response code="400">Dados inválidos ou regra de domínio violada.</response>
    /// <response code="409">Conflito de idempotência ou concorrência.</response>
    /// <response code="500">Erro interno durante o processamento.</response>
    [HttpPost("account")]
    [ProducesResponseType(typeof(string), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status500InternalServerError)]
    public Task<IActionResult> PostCreateAccount(
        [FromBody] CreateAccountCommand command,
        [FromHeader(Name = "Idempotency-Key"), Required] string idempotencyKey,
        CancellationToken cancellationToken)
    {
        command = command with { IdempotencyKey = idempotencyKey };

        return ExecuteAsync(
            () => _commandBus.SendAsync(command, cancellationToken),
            HttpStatusCode.Created);
    }

    /// <summary>
    /// Bloqueia uma conta do programa de fidelidade.
    /// </summary>
    /// <param name="command">Dados necessários para bloquear a conta.</param>
    /// <param name="idempotencyKey">Chave de idempotência da operação.</param>
    /// <param name="cancellationToken">Token de cancelamento da requisição.</param>
    /// <returns>Resultado da operação de bloqueio.</returns>
    /// <response code="200">Conta bloqueada com sucesso.</response>
    /// <response code="400">Dados inválidos ou regra de domínio violada.</response>
    /// <response code="409">Conflito de idempotência ou concorrência.</response>
    /// <response code="500">Erro interno durante o processamento.</response>
    [HttpPost("block")]
    [ProducesResponseType(typeof(string), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status500InternalServerError)]
    public Task<IActionResult> PostBlockAccount(
        [FromBody] BlockAccountCommand command,
        [FromHeader(Name = "Idempotency-Key"), Required] string idempotencyKey,
        CancellationToken cancellationToken)
    {
        command = command with { IdempotencyKey = idempotencyKey };

        return ExecuteAsync(
            () => _commandBus.SendAsync(command, cancellationToken),
            HttpStatusCode.OK);
    }

    /// <summary>
    /// Cancela uma conta do programa de fidelidade.
    /// </summary>
    /// <param name="command">Dados necessários para cancelar a conta.</param>
    /// <param name="idempotencyKey">Chave de idempotência da operação.</param>
    /// <param name="cancellationToken">Token de cancelamento da requisição.</param>
    /// <returns>Resultado da operação de cancelamento.</returns>
    /// <response code="200">Conta cancelada com sucesso.</response>
    /// <response code="400">Dados inválidos ou regra de domínio violada.</response>
    /// <response code="409">Conflito de idempotência ou concorrência.</response>
    /// <response code="500">Erro interno durante o processamento.</response>
    [HttpPost("cancel")]
    [ProducesResponseType(typeof(string), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status500InternalServerError)]
    public Task<IActionResult> PostCancelAccount(
        [FromBody] CancelAccountCommand command,
        [FromHeader(Name = "Idempotency-Key"), Required] string idempotencyKey,
        CancellationToken cancellationToken)
    {
        command = command with { IdempotencyKey = idempotencyKey };

        return ExecuteAsync(
            () => _commandBus.SendAsync(command, cancellationToken),
            HttpStatusCode.OK);
    }

    /// <summary>
    /// Credita pontos na conta de um usuário.
    /// </summary>
    /// <param name="command">Dados necessários para o crédito de pontos.</param>
    /// <param name="idempotencyKey">Chave de idempotência da operação.</param>
    /// <param name="cancellationToken">Token de cancelamento da requisição.</param>
    /// <returns>Resultado da operação de crédito.</returns>
    /// <response code="200">Pontos creditados com sucesso.</response>
    /// <response code="400">Dados inválidos ou regra de domínio violada.</response>
    /// <response code="409">Conflito de idempotência ou concorrência.</response>
    /// <response code="500">Erro interno durante o processamento.</response>
    [HttpPost("credit")]
    [ProducesResponseType(typeof(string), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status500InternalServerError)]
    public Task<IActionResult> PostCreditPoints(
        [FromBody] CreditPointsCommand command,
        [FromHeader(Name = "Idempotency-Key"), Required] string idempotencyKey,
        CancellationToken cancellationToken)
    {
        command = command with { IdempotencyKey = idempotencyKey };

        return ExecuteAsync(
            () => _commandBus.SendAsync(command, cancellationToken),
            HttpStatusCode.OK);
    }

    /// <summary>
    /// Debita pontos da conta de um usuário.
    /// </summary>
    /// <param name="command">Dados necessários para o débito de pontos.</param>
    /// <param name="idempotencyKey">Chave de idempotência da operação.</param>
    /// <param name="cancellationToken">Token de cancelamento da requisição.</param>
    /// <returns>Resultado da operação de débito.</returns>
    /// <response code="200">Pontos debitados com sucesso.</response>
    /// <response code="400">Dados inválidos ou regra de domínio violada.</response>
    /// <response code="409">Conflito de idempotência ou concorrência.</response>
    /// <response code="500">Erro interno durante o processamento.</response>
    [HttpPost("debit")]
    [ProducesResponseType(typeof(string), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status500InternalServerError)]
    public Task<IActionResult> PostDebitPoints(
        [FromBody] DebitPointsCommand command,
        [FromHeader(Name = "Idempotency-Key"), Required] string idempotencyKey,
        CancellationToken cancellationToken)
    {
        command = command with { IdempotencyKey = idempotencyKey };

        return ExecuteAsync(
            () => _commandBus.SendAsync(command, cancellationToken),
            HttpStatusCode.OK);
    }

    /// <summary>
    /// Resgata uma recompensa utilizando os pontos disponíveis na conta.
    /// </summary>
    /// <param name="command">Dados necessários para o resgate da recompensa.</param>
    /// <param name="idempotencyKey">Chave de idempotência da operação.</param>
    /// <param name="cancellationToken">Token de cancelamento da requisição.</param>
    /// <returns>Resultado da operação de resgate.</returns>
    /// <response code="200">Recompensa resgatada com sucesso.</response>
    /// <response code="400">Dados inválidos ou regra de domínio violada.</response>
    /// <response code="409">Conflito de idempotência ou concorrência.</response>
    /// <response code="500">Erro interno durante o processamento.</response>
    [HttpPost("redeem")]
    [ProducesResponseType(typeof(string), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status500InternalServerError)]
    public Task<IActionResult> PostRedeemReward(
        [FromBody] RedeemRewardCommand command,
        [FromHeader(Name = "Idempotency-Key"), Required] string idempotencyKey,
        CancellationToken cancellationToken)
    {
        command = command with { IdempotencyKey = idempotencyKey };

        return ExecuteAsync(
            () => _commandBus.SendAsync(command, cancellationToken),
            HttpStatusCode.OK);
    }

    /// <summary>
    /// Consulta os dados de uma conta pelo identificador do usuário.
    /// </summary>
    /// <param name="userId">Identificador do usuário.</param>
    /// <param name="cancellationToken">Token de cancelamento da requisição.</param>
    /// <returns>Dados da conta encontrada.</returns>
    /// <response code="200">Conta encontrada com sucesso.</response>
    /// <response code="404">Conta não encontrada.</response>
    /// <response code="500">Erro interno durante o processamento.</response>
    [HttpGet("account/{userId:guid}")]
    [ProducesResponseType(typeof(GetAccountResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status500InternalServerError)]
    public Task<IActionResult> GetAccount(
        Guid userId,
        CancellationToken cancellationToken)
        => ExecuteAsync(
            () => _queryBus.SendAsync(new GetAccountQuery(userId), cancellationToken),
            HttpStatusCode.OK);

    /// <summary>
    /// Consulta o saldo de pontos disponível na conta de um usuário.
    /// </summary>
    /// <param name="userId">Identificador do usuário.</param>
    /// <param name="cancellationToken">Token de cancelamento da requisição.</param>
    /// <returns>Saldo atual da conta.</returns>
    /// <response code="200">Saldo consultado com sucesso.</response>
    /// <response code="404">Conta não encontrada.</response>
    /// <response code="500">Erro interno durante o processamento.</response>
    [HttpGet("account/{userId:guid}/balance")]
    [ProducesResponseType(typeof(GetBalanceResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status500InternalServerError)]
    public Task<IActionResult> GetBalance(
        Guid userId,
        CancellationToken cancellationToken)
        => ExecuteAsync(
            () => _queryBus.SendAsync(new GetBalanceQuery(userId), cancellationToken),
            HttpStatusCode.OK);

    /// <summary>
    /// Consulta o histórico de transações de uma conta.
    /// </summary>
    /// <param name="userId">Identificador do usuário.</param>
    /// <param name="page">Número da página. Valor padrão: 1.</param>
    /// <param name="pageSize">Quantidade de registros por página. Valor padrão: 10.</param>
    /// <param name="cancellationToken">Token de cancelamento da requisição.</param>
    /// <returns>Histórico paginado de transações.</returns>
    /// <response code="200">Transações consultadas com sucesso.</response>
    /// <response code="404">Conta não encontrada.</response>
    /// <response code="500">Erro interno durante o processamento.</response>
    [HttpGet("account/{userId:guid}/transactions")]
    [ProducesResponseType(typeof(GetTransactionsResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status500InternalServerError)]
    public Task<IActionResult> GetTransactions(
        Guid userId,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 10,
        CancellationToken cancellationToken = default)
        => ExecuteAsync(
            () => _queryBus.SendAsync(
                new GetTransactionsQuery(userId, page, pageSize),
                cancellationToken),
            HttpStatusCode.OK);
}
