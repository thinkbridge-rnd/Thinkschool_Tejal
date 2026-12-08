using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using QuotesApi.Endpoints;
using QuotesApi.Extensions;
using QuotesApi.Middleware;
using QuotesApi.Models;
using QuotesApi.Repositories;
using QuotesApi.Services;

var expectedUtcNow = new DateTimeOffset(
    2025, 2, 3, 4, 5, 6, TimeSpan.Zero).AddTicks(1234567);
var fixedClock = new FixedClock(expectedUtcNow);
var quoteId = Guid.NewGuid();
var collections = new InMemoryCollectionRepository();

var builder = WebApplication.CreateBuilder();
builder.WebHost.UseUrls("http://127.0.0.1:0");
builder.Services.AddInfrastructure(builder.Configuration);
builder.Services.AddTransient<ExceptionHandlingMiddleware>();

AssertLifetime<IClock>(builder.Services, ServiceLifetime.Singleton);
AssertLifetime<QuotesApi.Data.QuotesDbContext>(
    builder.Services, ServiceLifetime.Scoped);
AssertLifetime<IQuoteRepositories>(
    builder.Services, ServiceLifetime.Scoped);
AssertLifetime<ICollectionRepository>(
    builder.Services, ServiceLifetime.Scoped);
AssertLifetime<ExceptionHandlingMiddleware>(
    builder.Services, ServiceLifetime.Transient);

builder.Services.Replace(ServiceDescriptor.Singleton<IClock>(fixedClock));
builder.Services.Replace(
    ServiceDescriptor.Singleton<ICollectionRepository>(collections));
builder.Services.Replace(
    ServiceDescriptor.Singleton<IQuoteRepositories>(
        new ExistingQuoteRepository(quoteId)));

await using var app = builder.Build();
app.UseMiddleware<ExceptionHandlingMiddleware>();
app.MapCollectionEndpoints();
await app.StartAsync();

try
{
    var server = app.Services.GetRequiredService<IServer>();
    var address = server.Features
        .Get<IServerAddressesFeature>()!
        .Addresses
        .Single();

    using var client = new HttpClient { BaseAddress = new Uri(address) };
    var ownerId = Guid.NewGuid();
    var createResponse = await client.PostAsJsonAsync(
        "/api/collections",
        new CreateCollectionRequest { Name = "Clock test", OwnerId = ownerId });
    Ensure(createResponse.StatusCode == HttpStatusCode.Created,
        "Expected collection creation to return 201.");

    var created = await createResponse.Content
        .ReadFromJsonAsync<CollectionResponse>()
        ?? throw new InvalidOperationException("Collection response was empty.");

    var addResponse = await client.PostAsJsonAsync(
        $"/api/collections/{created.Id}/items",
        new AddCollectionItemRequest { QuoteId = quoteId });
    Ensure(addResponse.StatusCode == HttpStatusCode.NoContent,
        "Expected quote addition to return 204.");

    var collectionResponse = await client.GetAsync(
        $"/api/collections/{created.Id}");
    Ensure(collectionResponse.StatusCode == HttpStatusCode.OK,
        "Expected collection retrieval to return 200.");

    var result = await collectionResponse.Content
        .ReadFromJsonAsync<CollectionResponse>()
        ?? throw new InvalidOperationException("Collection response was empty.");

    Ensure(result.Items.Count == 1, "Expected one collection item.");
    Ensure(result.Items[0].AddedAt == expectedUtcNow,
        $"Expected fixed timestamp {expectedUtcNow:O}, got {result.Items[0].AddedAt:O}.");

    Console.WriteLine(
        "PASS: fixed clock timestamp flows through the endpoint; expected DI lifetimes are registered.");
}
finally
{
    await app.StopAsync();
}

static void AssertLifetime<T>(
    IServiceCollection services,
    ServiceLifetime expectedLifetime)
{
    var descriptors = services
        .Where(descriptor => descriptor.ServiceType == typeof(T))
        .ToArray();

    Ensure(
        descriptors.Length == 1 && descriptors[0].Lifetime == expectedLifetime,
        $"Expected {typeof(T).Name} to be registered exactly once as {expectedLifetime}.");
}

static void Ensure(bool condition, string message)
{
    if (!condition)
        throw new InvalidOperationException(message);
}

sealed class FixedClock(DateTimeOffset utcNow) : IClock
{
    public DateTimeOffset UtcNow { get; } = utcNow;
}

sealed class InMemoryCollectionRepository : ICollectionRepository
{
    private readonly Dictionary<Guid, Collection> _collections = [];

    public Task<Collection?> GetByIdAsync(Guid id, CancellationToken ct) =>
        Task.FromResult(_collections.GetValueOrDefault(id));

    public Task<Collection> AddAsync(Collection collection, CancellationToken ct)
    {
        _collections.Add(collection.Id, collection);
        return Task.FromResult(collection);
    }

    public Task UpdateAsync(Collection collection, CancellationToken ct) =>
        Task.CompletedTask;

    public Task<bool> DeleteAsync(Guid id, CancellationToken ct) =>
        Task.FromResult(_collections.Remove(id));
}

sealed class ExistingQuoteRepository(Guid existingQuoteId) : IQuoteRepositories
{
    public Task<(List<Quote> items, int totalCount)> GetPagedAsync(
        int page, int size, CancellationToken ct) =>
        throw new NotSupportedException();

    public Task<Quote> AddAsync(Quote quote, CancellationToken ct) =>
        throw new NotSupportedException();

    public Task<Quote?> GetByIdAsync(Guid id, CancellationToken ct) =>
        Task.FromResult<Quote?>(id == existingQuoteId ? new Quote() : null);

    public Task<bool> DeleteAsync(Guid id, CancellationToken ct) =>
        throw new NotSupportedException();
}
