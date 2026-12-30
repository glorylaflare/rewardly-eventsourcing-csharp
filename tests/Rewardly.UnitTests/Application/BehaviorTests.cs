using FluentValidation;
using FluentValidation.Results;
using Microsoft.Extensions.Logging;
using NSubstitute;
using Rewardly.Application.Interfaces.Persistence;
using Rewardly.Application.Interfaces.Pipeline;
using Rewardly.Application.Pipeline.Behaviors;
using Rewardly.Application.Queries.v1.GetTransactions;
using Rewardly.Domain.Entities;
using Rewardly.Domain.Enums;
using Rewardly.Domain.Errors;
using Rewardly.Domain.Exceptions;
using Rewardly.UnitTests.Support;
using System.Text.Json;

namespace Rewardly.UnitTests.Application;

public class ValidationBehaviorTests
{
    public sealed class PositiveValueValidator : AbstractValidator<PlainCommand>
    {
        public PositiveValueValidator() => RuleFor(c => c.Value).GreaterThan(0).WithMessage("value must be positive");
    }

    public sealed class EvenValueValidator : AbstractValidator<PlainCommand>
    {
        public EvenValueValidator() => RuleFor(c => c.Value).Must(v => v % 2 == 0).WithMessage("value must be even");
    }

    [Fact]
    public async Task HandleAsync_WithoutValidators_ShouldCallNext()
    {
        var behavior = new ValidationBehavior<PlainCommand, string>(Array.Empty<IValidator<PlainCommand>>());

        string result = await behavior.HandleAsync(new PlainCommand(1), () => Task.FromResult("ok"), CancellationToken.None);

        Assert.Equal("ok", result);
    }

    [Fact]
    public async Task HandleAsync_WithValidRequest_ShouldCallNext()
    {
        var behavior = new ValidationBehavior<PlainCommand, string>(new IValidator<PlainCommand>[] { new PositiveValueValidator(), new EvenValueValidator() });

        string result = await behavior.HandleAsync(new PlainCommand(2), () => Task.FromResult("ok"), CancellationToken.None);

        Assert.Equal("ok", result);
    }

    [Fact]
    public async Task HandleAsync_WithInvalidRequest_ShouldThrowAllErrorsAndSkipNext()
    {
        var behavior = new ValidationBehavior<PlainCommand, string>(new IValidator<PlainCommand>[] { new PositiveValueValidator(), new EvenValueValidator() });
        bool nextCalled = false;

        ValidationException ex = await Assert.ThrowsAsync<ValidationException>(
            () => behavior.HandleAsync(new PlainCommand(-1), () => { nextCalled = true; return Task.FromResult("ok"); }, CancellationToken.None));

        Assert.False(nextCalled);
        Assert.Contains(ex.Errors, e => e.PropertyName == nameof(PlainCommand.Value) && e.ErrorMessage == "value must be positive");
        Assert.Contains(ex.Errors, e => e.ErrorMessage == "value must be even");
    }

    /// <summary>
    /// BUG conhecido: o ValidationContext Ã© compartilhado entre os validators, entÃ£o os erros do primeiro
    /// validator sÃ£o reportados novamente pelos demais (aqui: 4 erros em vez de 2).
    /// </summary>
    [Fact]
    public async Task HandleAsync_WithMultipleValidators_ShouldNotDuplicateErrors()
    {
        var behavior = new ValidationBehavior<PlainCommand, string>(new IValidator<PlainCommand>[] { new PositiveValueValidator(), new EvenValueValidator() });

        ValidationException ex = await Assert.ThrowsAsync<ValidationException>(
            () => behavior.HandleAsync(new PlainCommand(-1), () => Task.FromResult("ok"), CancellationToken.None));

        Assert.Equal(2, ex.Errors.Count());
    }

    [Fact]
    public async Task HandleAsync_ShouldForwardCancellationTokenToValidators()
    {
        IValidator<PlainCommand> validator = Substitute.For<IValidator<PlainCommand>>();
        validator.ValidateAsync(Arg.Any<IValidationContext>(), Arg.Any<CancellationToken>()).Returns(new ValidationResult());
        using CancellationTokenSource cts = new();

        await new ValidationBehavior<PlainCommand, string>(new[] { validator })
            .HandleAsync(new PlainCommand(1), () => Task.FromResult("ok"), cts.Token);

        await validator.Received(1).ValidateAsync(Arg.Any<IValidationContext>(), cts.Token);
    }
}

public class GetTransactionsQueryValidatorTests
{
    private readonly GetTransactionsQueryValidator _validator = new();

    [Theory]
    [InlineData(1, 1)]
    [InlineData(5, 100)]
    [InlineData(1, 50)]
    public void Validate_WithValidPaging_ShouldBeValid(int page, int pageSize)
        => Assert.True(_validator.Validate(new GetTransactionsQuery(Guid.NewGuid(), page, pageSize)).IsValid);

    [Theory]
    [InlineData(0, 10)]
    [InlineData(-1, 10)]
    [InlineData(1, 0)]
    [InlineData(1, 101)]
    public void Validate_WithInvalidPaging_ShouldBeInvalid(int page, int pageSize)
        => Assert.False(_validator.Validate(new GetTransactionsQuery(Guid.NewGuid(), page, pageSize)).IsValid);
}

public class LoggingBehaviorTests
{
    [Fact]
    public async Task HandleAsync_ShouldLogStartAndEndAndReturnHandlerResult()
    {
        ListLogger<LoggingBehavior<PlainCommand, string>> logger = new();
        var behavior = new LoggingBehavior<PlainCommand, string>(logger);

        string result = await behavior.HandleAsync(new PlainCommand(1), () => Task.FromResult("done"), CancellationToken.None);

        Assert.Equal("done", result);
        Assert.Equal(2, logger.Entries.Count);
        Assert.All(logger.Entries, e => Assert.Equal(LogLevel.Information, e.Level));
        Assert.Contains("Handling command PlainCommand", logger.Entries[0].Message);
        Assert.Contains("Handled command PlainCommand", logger.Entries[1].Message);
    }

    [Fact]
    public async Task HandleAsync_ShouldNotLogRequestPayload()
    {
        ListLogger<LoggingBehavior<TestCommand, string>> logger = new();

        await new LoggingBehavior<TestCommand, string>(logger)
            .HandleAsync(new TestCommand("secret-key", 123456), () => Task.FromResult("done"), CancellationToken.None);

        Assert.DoesNotContain(logger.Entries, e => e.Message.Contains("secret-key") || e.Message.Contains("123456"));
    }

    [Fact]
    public async Task HandleAsync_WhenNextThrows_ShouldLogFailureWarningAndPropagate()
    {
        ListLogger<LoggingBehavior<PlainCommand, string>> logger = new();
        var behavior = new LoggingBehavior<PlainCommand, string>(logger);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => behavior.HandleAsync(new PlainCommand(1), () => throw new InvalidOperationException("boom"), CancellationToken.None));

        Assert.Equal(2, logger.Entries.Count);
        Assert.Equal(LogLevel.Warning, logger.Entries[1].Level);
        Assert.Contains("failed", logger.Entries[1].Message);
        Assert.Contains("InvalidOperationException", logger.Entries[1].Message);
    }
}

public class ExceptionBehaviorTests
{
    [Fact]
    public async Task HandleAsync_WhenSuccessful_ShouldReturnResultWithoutLogging()
    {
        ListLogger<ExceptionBehavior<PlainCommand, string>> logger = new();

        string result = await new ExceptionBehavior<PlainCommand, string>(logger)
            .HandleAsync(new PlainCommand(1), () => Task.FromResult("ok"), CancellationToken.None);

        Assert.Equal("ok", result);
        Assert.Empty(logger.Entries);
    }

    [Fact]
    public async Task HandleAsync_WhenNextThrowsDomainException_ShouldRethrowWithoutLogging()
    {
        ListLogger<ExceptionBehavior<PlainCommand, string>> logger = new();
        DomainException thrown = new("d", "C");

        Exception caught = await Assert.ThrowsAsync<DomainException>(
            () => new ExceptionBehavior<PlainCommand, string>(logger).HandleAsync(new PlainCommand(1), () => throw thrown, CancellationToken.None));

        Assert.Same(thrown, caught);
        Assert.Empty(logger.Entries);
    }

    [Fact]
    public async Task HandleAsync_WhenNextThrowsUnexpectedException_ShouldLogErrorAndRethrowSameException()
    {
        ListLogger<ExceptionBehavior<PlainCommand, string>> logger = new();
        Exception thrown = new InvalidOperationException("boom");
        int calls = 0;

        Exception caught = await Assert.ThrowsAnyAsync<Exception>(
            () => new ExceptionBehavior<PlainCommand, string>(logger).HandleAsync(new PlainCommand(1), () => { calls++; throw thrown; }, CancellationToken.None));

        Assert.Same(thrown, caught);
        Assert.Equal(1, calls);
        var entry = Assert.Single(logger.Entries);
        Assert.Equal(LogLevel.Error, entry.Level);
        Assert.Same(thrown, entry.Exception);
    }
}

public class IdempotencyBehaviorTests
{
    private readonly IIdempotencyStore _store = Substitute.For<IIdempotencyStore>();
    private readonly IdempotencyBehavior<TestCommand, string> _behavior;

    public IdempotencyBehaviorTests()
    {
        _behavior = new IdempotencyBehavior<TestCommand, string>(_store);
    }

    private static string Hash(object request)
        => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(JsonSerializer.Serialize(request, request.GetType()))));

    private static IdempotencyRecord Existing(TestCommand command, IdempotencyStatus status, string? response = null)
        => IdempotencyRecord.Restore(
            command.IdempotencyKey,
            typeof(TestCommand).FullName!,
            Hash(command),
            status,
            response,
            DateTime.UtcNow,
            status == IdempotencyStatus.Completed ? DateTime.UtcNow : null);

    [Fact]
    public async Task HandleAsync_WithNewKey_ShouldAcquireExecuteAndComplete()
    {
        TestCommand command = new("key-1", 10);
        _store.TryAcquireAsync(Arg.Any<IdempotencyRecord>(), Arg.Any<CancellationToken>()).Returns(true);
        int calls = 0;

        string result = await _behavior.HandleAsync(command, () => { calls++; return Task.FromResult("response"); }, CancellationToken.None);

        Assert.Equal("response", result);
        Assert.Equal(1, calls);
        await _store.Received(1).TryAcquireAsync(
            Arg.Is<IdempotencyRecord>(r => r.IdempotencyKey == "key-1" && r.CommandType == typeof(TestCommand).FullName && r.RequestHash == Hash(command)),
            Arg.Any<CancellationToken>());
        await _store.Received(1).CompleteAsync(
            Arg.Is<IdempotencyRecord>(r => r.Status == IdempotencyStatus.Completed && r.Response == "\"response\""),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_RepeatedCompletedRequest_ShouldReturnStoredResponseWithoutExecutingHandler()
    {
        TestCommand command = new("key-1", 10);
        _store.TryAcquireAsync(Arg.Any<IdempotencyRecord>(), Arg.Any<CancellationToken>()).Returns(false);
        _store.FindAsync("key-1", Arg.Any<CancellationToken>()).Returns(Existing(command, IdempotencyStatus.Completed, "\"stored\""));
        int calls = 0;

        string result = await _behavior.HandleAsync(command, () => { calls++; return Task.FromResult("new"); }, CancellationToken.None);

        Assert.Equal("stored", result);
        Assert.Equal(0, calls);
        await _store.DidNotReceive().CompleteAsync(Arg.Any<IdempotencyRecord>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_SameKeyWithDifferentPayload_ShouldThrowConflict()
    {
        _store.TryAcquireAsync(Arg.Any<IdempotencyRecord>(), Arg.Any<CancellationToken>()).Returns(false);
        _store.FindAsync("key-1", Arg.Any<CancellationToken>()).Returns(Existing(new TestCommand("key-1", 10), IdempotencyStatus.Completed, "\"x\""));

        var ex = await Assert.ThrowsAsync<IdempotencyConflictException>(
            () => _behavior.HandleAsync(new TestCommand("key-1", 99), () => Task.FromResult("new"), CancellationToken.None));

        Assert.Equal(IdempotencyErrorCodes.IdempotencyConflict, ex.ErrorCode);
    }

    [Fact]
    public async Task HandleAsync_SameKeyWithDifferentCommandType_ShouldThrowConflict()
    {
        TestCommand command = new("key-1", 10);
        _store.TryAcquireAsync(Arg.Any<IdempotencyRecord>(), Arg.Any<CancellationToken>()).Returns(false);
        _store.FindAsync("key-1", Arg.Any<CancellationToken>()).Returns(
            IdempotencyRecord.Restore("key-1", "Other.Command", Hash(command), IdempotencyStatus.Completed, "\"x\"", DateTime.UtcNow, DateTime.UtcNow));

        await Assert.ThrowsAsync<IdempotencyConflictException>(
            () => _behavior.HandleAsync(command, () => Task.FromResult("new"), CancellationToken.None));
    }

    [Fact]
    public async Task HandleAsync_WhenRecordStillProcessing_ShouldThrowInProgress()
    {
        TestCommand command = new("key-1", 10);
        _store.TryAcquireAsync(Arg.Any<IdempotencyRecord>(), Arg.Any<CancellationToken>()).Returns(false);
        _store.FindAsync("key-1", Arg.Any<CancellationToken>()).Returns(Existing(command, IdempotencyStatus.Processing));

        var ex = await Assert.ThrowsAsync<IdempotencyInProgressException>(
            () => _behavior.HandleAsync(command, () => Task.FromResult("new"), CancellationToken.None));

        Assert.Equal(IdempotencyErrorCodes.IdempotencyAlreadyBeingProcessed, ex.ErrorCode);
    }

    [Fact]
    public async Task HandleAsync_WhenAcquireFailsAndRecordVanished_ShouldThrowConflict()
    {
        _store.TryAcquireAsync(Arg.Any<IdempotencyRecord>(), Arg.Any<CancellationToken>()).Returns(false);
        _store.FindAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns((IdempotencyRecord?)null);

        await Assert.ThrowsAsync<IdempotencyConflictException>(
            () => _behavior.HandleAsync(new TestCommand("key-1", 1), () => Task.FromResult("x"), CancellationToken.None));
    }

    [Fact]
    public async Task HandleAsync_WhenHandlerThrows_ShouldReleaseKeyAndRethrow()
    {
        _store.TryAcquireAsync(Arg.Any<IdempotencyRecord>(), Arg.Any<CancellationToken>()).Returns(true);
        InvalidOperationException failure = new("boom");

        var caught = await Assert.ThrowsAsync<InvalidOperationException>(
            () => _behavior.HandleAsync(new TestCommand("key-1", 1), () => throw failure, CancellationToken.None));

        Assert.Same(failure, caught);
        await _store.Received(1).ReleaseAsync("key-1", Arg.Any<CancellationToken>());
        await _store.DidNotReceive().CompleteAsync(Arg.Any<IdempotencyRecord>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_WhenCompletingFails_ShouldPropagateAndNotReleaseKey()
    {
        _store.TryAcquireAsync(Arg.Any<IdempotencyRecord>(), Arg.Any<CancellationToken>()).Returns(true);
        _store.CompleteAsync(Arg.Any<IdempotencyRecord>(), Arg.Any<CancellationToken>()).Returns(Task.FromException(new InvalidOperationException("db down")));

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => _behavior.HandleAsync(new TestCommand("key-1", 1), () => Task.FromResult("done"), CancellationToken.None));

        await _store.DidNotReceive().ReleaseAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_ShouldForwardCancellationTokenToStore()
    {
        using CancellationTokenSource cts = new();
        _store.TryAcquireAsync(Arg.Any<IdempotencyRecord>(), Arg.Any<CancellationToken>()).Returns(true);

        await _behavior.HandleAsync(new TestCommand("key-1", 1), () => Task.FromResult("done"), cts.Token);

        await _store.Received(1).TryAcquireAsync(Arg.Any<IdempotencyRecord>(), cts.Token);
        await _store.Received(1).CompleteAsync(Arg.Any<IdempotencyRecord>(), cts.Token);
    }

    [Fact]
    public async Task HandleAsync_ForCommandWithoutIdempotencyMarker_ShouldBypassStore()
    {
        var behavior = new IdempotencyBehavior<PlainCommand, string>(_store);

        string result = await behavior.HandleAsync(new PlainCommand(1), () => Task.FromResult("plain"), CancellationToken.None);

        Assert.Equal("plain", result);
        Assert.Empty(_store.ReceivedCalls());
    }

    [Fact]
    public async Task HandleAsync_ForQuery_ShouldBypassStore()
    {
        var behavior = new IdempotencyBehavior<TestQuery, string>(_store);

        string result = await behavior.HandleAsync(new TestQuery(1), () => Task.FromResult("query"), CancellationToken.None);

        Assert.Equal("query", result);
        Assert.Empty(_store.ReceivedCalls());
    }

    [Fact]
    public async Task HandleAsync_SamePayload_ShouldProduceSameHashAndChangedPayloadChangesIt()
    {
        List<string> hashes = new();
        _store.TryAcquireAsync(Arg.Do<IdempotencyRecord>(r => hashes.Add(r.RequestHash)), Arg.Any<CancellationToken>()).Returns(true);

        await _behavior.HandleAsync(new TestCommand("a", 1), () => Task.FromResult("x"), CancellationToken.None);
        await _behavior.HandleAsync(new TestCommand("a", 1), () => Task.FromResult("x"), CancellationToken.None);
        await _behavior.HandleAsync(new TestCommand("a", 2), () => Task.FromResult("x"), CancellationToken.None);

        Assert.Equal(hashes[0], hashes[1]);
        Assert.NotEqual(hashes[0], hashes[2]);
    }

    [Fact]
    public async Task HandleAsync_WithBlankKey_CurrentBehavior_FailsWithArgumentException()
    {
        // Documenta o comportamento atual: chave vazia estoura no IdempotencyRecord (a API bloqueia antes via [Required]).
        await Assert.ThrowsAsync<ArgumentException>(
            () => _behavior.HandleAsync(new TestCommand("", 1), () => Task.FromResult("x"), CancellationToken.None));
    }
}
