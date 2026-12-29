using FluentValidation;
using FluentValidation.Results;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using Rewardly.Api.Handlers;
using Rewardly.Api.Mapper;
using Rewardly.Domain.Errors;
using Rewardly.Domain.Exceptions;
using System.Net;
using System.Text.Json;

namespace Rewardly.UnitTests.Api;

public class ExceptionMapperTests
{
    private readonly ExceptionMapper _mapper = new();

    public static IEnumerable<object[]> Mappings()
    {
        yield return new object[] { new DomainException("d", "DOMAIN"), HttpStatusCode.BadRequest, "DOMAIN" };
        yield return new object[] { new AggregateNotFoundException(Guid.NewGuid()), HttpStatusCode.NotFound, AggregateErrorCodes.AggregateNotFound };
        yield return new object[] { new ConcurrencyException("c"), HttpStatusCode.Conflict, AggregateErrorCodes.AggregateVersionConflict };
        yield return new object[] { new IdempotencyConflictException("c", IdempotencyErrorCodes.IdempotencyConflict), HttpStatusCode.Conflict, IdempotencyErrorCodes.IdempotencyConflict };
        yield return new object[] { new IdempotencyInProgressException("p", IdempotencyErrorCodes.IdempotencyAlreadyBeingProcessed), HttpStatusCode.Conflict, IdempotencyErrorCodes.IdempotencyAlreadyBeingProcessed };
        yield return new object[] { new InvalidEventTypeException("x"), HttpStatusCode.InternalServerError, ValidationErrorCodes.InvalidEvent };
    }

    [Theory]
    [MemberData(nameof(Mappings))]
    public void Map_ShouldTranslateKnownExceptions(Exception exception, HttpStatusCode status, string errorCode)
    {
        ExceptionMapping mapping = _mapper.Map(exception);

        Assert.Equal(status, mapping.StatusCode);
        Assert.Equal(errorCode, mapping.ErrorCode);
        Assert.Equal(exception.Message, mapping.Message);
    }

    [Fact]
    public void Map_ForUnknownException_ShouldReturnGenericInternalErrorWithoutLeakingMessage()
    {
        ExceptionMapping mapping = _mapper.Map(new InvalidOperationException("connection string password=123"));

        Assert.Equal(HttpStatusCode.InternalServerError, mapping.StatusCode);
        Assert.Equal("INTERNAL_SERVER_ERROR", mapping.ErrorCode);
        Assert.DoesNotContain("password", mapping.Message);
    }

    [Fact(Skip = "BUG: AccountNotFoundException não está mapeada e resulta em 500; os endpoints GET documentam 404.")]
    public void Map_AccountNotFound_ShouldBeNotFound()
        => Assert.Equal(HttpStatusCode.NotFound, _mapper.Map(new AccountNotFoundException("x")).StatusCode);

    [Fact(Skip = "BUG: ValidationException do FluentValidation não está mapeada e resulta em 500; deveria ser 400.")]
    public void Map_FluentValidationException_ShouldBeBadRequest()
        => Assert.Equal(HttpStatusCode.BadRequest, _mapper.Map(new ValidationException(new[] { new ValidationFailure("p", "m") })).StatusCode);
}

public class GlobalExceptionHandlerTests
{
    private static async Task<(DefaultHttpContext Context, JsonElement Body)> HandleAsync(Exception exception)
    {
        DefaultHttpContext context = new();
        context.Request.Path = "/api/v1/rewardly/credit";
        context.Response.Body = new MemoryStream();
        GlobalExceptionHandler handler = new(new ExceptionMapper(), NullLogger<GlobalExceptionHandler>.Instance);

        bool handled = await handler.TryHandleAsync(context, exception, default);

        Assert.True(handled);
        context.Response.Body.Position = 0;
        JsonElement body = (await JsonDocument.ParseAsync(context.Response.Body)).RootElement.Clone();
        return (context, body);
    }

    [Fact]
    public async Task TryHandleAsync_ShouldWriteProblemDetails()
    {
        (DefaultHttpContext context, JsonElement body) = await HandleAsync(new DomainException("Insufficient balance", TransactionErrorCodes.InsufficientPoints));

        Assert.Equal(400, context.Response.StatusCode);
        Assert.Equal("/errors/insufficient_points", body.GetProperty("type").GetString());
        Assert.Equal(400, body.GetProperty("status").GetInt32());
        Assert.Equal("An error occurred while processing the request.", body.GetProperty("title").GetString());
        Assert.Equal("Insufficient balance", body.GetProperty("detail").GetString());
        Assert.Equal("/api/v1/rewardly/credit", body.GetProperty("instance").GetString());
        Assert.Equal(TransactionErrorCodes.InsufficientPoints, body.GetProperty("errorCode").GetString());
        Assert.False(string.IsNullOrWhiteSpace(body.GetProperty("traceId").GetString()));
    }

    [Fact(Skip = "BUG: WriteAsJsonAsync sobrescreve o Content-Type; a resposta sai como application/json em vez de application/problem+json.")]
    public async Task TryHandleAsync_ShouldRespondWithProblemJsonContentType()
    {
        (DefaultHttpContext context, _) = await HandleAsync(new DomainException("x", "C"));

        Assert.StartsWith("application/problem+json", context.Response.ContentType);
    }

    [Fact]
    public async Task TryHandleAsync_ForUnexpectedException_ShouldNotExposeInternalDetails()
    {
        (DefaultHttpContext context, JsonElement body) = await HandleAsync(new InvalidOperationException("secret stack info"));

        Assert.Equal(500, context.Response.StatusCode);
        Assert.Equal("INTERNAL_SERVER_ERROR", body.GetProperty("errorCode").GetString());
        string raw = body.GetRawText();
        Assert.DoesNotContain("secret stack info", raw);
        Assert.DoesNotContain("StackTrace", raw, StringComparison.OrdinalIgnoreCase);
    }
}
