using QuotesApi.Endpoints;
using QuotesApi.Extensions;
using QuotesApi.Middleware;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddInfrastructure(
    builder.Configuration,
    builder.Environment.ContentRootPath);

builder.Services.AddTransient<ExceptionHandlingMiddleware>();

var app = builder.Build();

app.UseMiddleware<ExceptionHandlingMiddleware>();

app.MapQuoteEndpoints();
app.MapPerformanceEndpoints();

await app.ApplyMigrationsAsync();

app.Run();