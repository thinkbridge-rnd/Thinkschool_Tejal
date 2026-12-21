using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Piece2.Exceptions;

namespace Piece2.Middleware;

public class ExceptionHandlingMiddleware : IMiddleware
{
    private readonly ILogger<ExceptionHandlingMiddleware> _logger;

    public ExceptionHandlingMiddleware(
        ILogger<ExceptionHandlingMiddleware> logger)
    {
        _logger = logger;
    }

    public async Task InvokeAsync(
        HttpContext context,
        RequestDelegate next)
    {
        try
        {
            await next(context);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            if (context.Response.HasStarted)
                throw;

            var (statusCode, title, detail) = ex switch
            {
                InvalidCollectionNameException =>
                    (StatusCodes.Status400BadRequest, "Invalid collection name", ex.Message),
                DuplicateCollectionItemException =>
                    (StatusCodes.Status409Conflict, "Duplicate collection item", ex.Message),
                CollectionItemLimitExceededException =>
                    (StatusCodes.Status409Conflict, "Collection item limit exceeded", ex.Message),
                CollectionItemNotFoundException =>
                    (StatusCodes.Status404NotFound, "Collection item not found", ex.Message),
                DbUpdateConcurrencyException =>
                    (StatusCodes.Status409Conflict, "Collection changed",
                        "The collection was modified by another request. Reload it and try again."),
                _ =>
                    (StatusCodes.Status500InternalServerError,
                        "An unexpected error occurred.",
                        "The server could not process your request.")
            };

            if (statusCode == StatusCodes.Status500InternalServerError)
            {
                _logger.LogError(
                    ex,
                    "Unhandled exception for {Method} {Path}",
                    context.Request.Method,
                    context.Request.Path);
            }
            else
            {
                _logger.LogWarning(
                    ex,
                    "Handled request exception for {Method} {Path} with status {StatusCode}",
                    context.Request.Method,
                    context.Request.Path,
                    statusCode);
            }

            context.Response.Clear();
            context.Response.StatusCode = statusCode;

            var problem = new ProblemDetails
            {
                Status = statusCode,
                Title = title,
                Detail = detail,
                Instance = context.Request.Path
            };

            problem.Extensions["traceId"] =
                context.TraceIdentifier;

            // Pass the content type to WriteAsJsonAsync: setting Response.ContentType
            // beforehand is overwritten with "application/json" by the serializer.
            await context.Response.WriteAsJsonAsync(
                problem,
                options: null,
                contentType: "application/problem+json",
                cancellationToken: context.RequestAborted);
        }
    }
}