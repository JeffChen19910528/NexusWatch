using FluentValidation;
using NexusWatch.Server.Services;

namespace NexusWatch.Server.Api;

public sealed class ValidationFilter<T>(IValidator<T> validator) : IEndpointFilter where T : class
{
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var model = context.Arguments.OfType<T>().FirstOrDefault();
        if (model is null) return Results.Problem("A request body is required.", statusCode: 400);
        var result = await validator.ValidateAsync(model, context.HttpContext.RequestAborted);
        return result.IsValid ? await next(context) : Results.ValidationProblem(result.ToDictionary());
    }
}

public static class EndpointExtensions
{
    public static RouteHandlerBuilder Validate<T>(this RouteHandlerBuilder builder) where T : class =>
        builder.AddEndpointFilter<ValidationFilter<T>>();

    public static IResult Conflict(string message) => Results.Problem(message, statusCode: 409);
    public static IResult Invalid(string message) => Results.Problem(message, statusCode: 400);
}

/// <summary>The single mapping from service outcomes to HTTP responses.</summary>
public static class ServiceResults
{
    public static IResult ToProblem(this ServiceError error) => error.Kind switch
    {
        ErrorKind.NotFound => Results.NotFound(),
        ErrorKind.Conflict => EndpointExtensions.Conflict(error.Message),
        ErrorKind.Unauthorized => Results.Problem(error.Message, statusCode: 401),
        _ => EndpointExtensions.Invalid(error.Message),
    };

    public static IResult NoContent(this ServiceError? error) => error?.ToProblem() ?? Results.NoContent();

    public static IResult Created(this (Guid Id, ServiceError? Error) outcome, string collectionUrl) =>
        outcome.Error?.ToProblem() ?? Results.Created($"{collectionUrl}/{outcome.Id}", new { outcome.Id });
}
