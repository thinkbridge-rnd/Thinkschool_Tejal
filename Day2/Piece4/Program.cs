using Piece4.Endpoints;
using Piece4.Extensions;
using Piece4.Middleware;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddInfrastructure(builder.Configuration);

builder.Services.AddTransient<ExceptionHandlingMiddleware>();

var app = builder.Build();

app.UseMiddleware<ExceptionHandlingMiddleware>();

app.MapQuoteEndpoints();
app.MapCollectionEndpoints();

await app.ApplyMigrationsAsync(app.Lifetime.ApplicationStopping);

app.Run();