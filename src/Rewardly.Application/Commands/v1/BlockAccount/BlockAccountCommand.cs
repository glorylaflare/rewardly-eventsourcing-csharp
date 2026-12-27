using Rewardly.Application.Interfaces.Bus.Command;

namespace Rewardly.Application.Commands.v1.BlockAccount;

public sealed record BlockAccountCommand(Guid AggregateId, string Reason, string IdempotencyKey) : IIdempotencyCommand<bool>;
