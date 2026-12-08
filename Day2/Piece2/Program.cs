using Piece2.Endpoints;
using Piece2.Extensions;
using Piece2.Middleware;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddInfrastructure(builder.Configuration);

builder.Services.AddTransient<ExceptionHandlingMiddleware>();

var app = builder.Build();

app.UseMiddleware<ExceptionHandlingMiddleware>();

app.MapQuoteEndpoints();
app.MapCollectionEndpoints();

await app.ApplyMigrationsAsync(app.Lifetime.ApplicationStopping);

app.Run();