using Rewardly.Application.Interfaces.Bus.Command;
using Rewardly.Application.Interfaces.Persistence;
using Rewardly.Domain.Entities;
using Rewardly.Domain.Enums;
using Rewardly.Domain.Errors;
using Rewardly.Domain.Exceptions;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Rewardly.Application.Pipeline.Behaviors;

public class IdempotencyBehavior<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse>
    where TRequest : IRequest<TResponse>
{
    private readonly IIdempotencyStore _store;

    public IdempotencyBehavior(IIdempotencyStore store)
    {
        _store = store;
    }

    public async Task<TResponse> HandleAsync(TRequest request, RequestHandlerDelegate<TResponse> next, CancellationToken cancellationToken)
    {
        if (request is not IIdempotencyCommand<TResponse> command)
            return await next();

        string commandType = request.GetType().FullName!;
        string requestHash = GenerateHash(request);

        IdempotencyRecord record = new(command.IdempotencyKey, commandType, requestHash);

        bool acquire = await _store.TryAcquireAsync(record, cancellationToken);

        if (!acquire)
            return await HandleExistingRequestAsync(command.IdempotencyKey, commandType, requestHash, cancellationToken);


        TResponse response;

        try
        {
            response = await next();
        }
        catch
        {
            await _store.ReleaseAsync(command.IdempotencyKey, CancellationToken.None);

            throw;
        }

        string serializedResponse = JsonSerializer.Serialize(response);

        record.Complete(serializedResponse);

        await _store.CompleteAsync(record, cancellationToken);

        return response;
    }

    private async Task<TResponse> HandleExistingRequestAsync(string idempotencyKey, string commandType, string requestHash, CancellationToken cancellationToken)
    {
        IdempotencyRecord? existingRecord = await _store.FindAsync(idempotencyKey, cancellationToken);

        if (existingRecord is null)
            throw new IdempotencyConflictException("Idempotency record was not found after acquisition failure.",
                IdempotencyErrorCodes.IdempotencyConflict);

        if (existingRecord.CommandType != commandType || existingRecord.RequestHash != requestHash)
            throw new IdempotencyConflictException("The idempotency key was already used with a different request.",
                IdempotencyErrorCodes.IdempotencyConflict);

        if (existingRecord.Status == IdempotencyStatus.Processing)
            throw new IdempotencyInProgressException("A request with this idempotency key is already being processed.",
                IdempotencyErrorCodes.IdempotencyAlreadyBeingProcessed);

        return JsonSerializer.Deserialize<TResponse>(existingRecord.Response!)!;
    }

    private string GenerateHash(TRequest request)
    {
        string serializedRequest = JsonSerializer.Serialize(request);

        byte[] requestBytes = Encoding.UTF8.GetBytes(serializedRequest);
        byte[] hashBytes = SHA256.HashData(requestBytes);

        return Convert.ToHexString(hashBytes);
    }
}
