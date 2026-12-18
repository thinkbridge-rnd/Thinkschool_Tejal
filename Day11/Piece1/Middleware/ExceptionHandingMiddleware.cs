    using Microsoft.AspNetCore.Mvc;

    namespace QuotesApi.Middleware;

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
            catch (Exception ex)
            {
                _logger.LogError(
                    ex,
                    "Unhandled exception for {Method} {Path}",
                    context.Request.Method,
                    context.Request.Path);

                if (context.Response.HasStarted)
                    throw;

                context.Response.Clear();
                context.Response.StatusCode =
                    StatusCodes.Status500InternalServerError;

                var problem = new ProblemDetails
                {
                    Status = 500,
                    Title = "An unexpected error occurred.",
                    Detail = "The server could not process your request.",
                    Instance = context.Request.Path
                };

                problem.Extensions["traceId"] =
                    context.TraceIdentifier;

                context.Response.ContentType =
                    "application/problem+json";

                await context.Response.WriteAsJsonAsync(
                    problem,
                    cancellationToken: context.RequestAborted);
            }
        }
    }