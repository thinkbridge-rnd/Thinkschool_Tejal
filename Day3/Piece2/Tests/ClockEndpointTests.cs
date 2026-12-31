using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Piece2.Endpoints;
using Piece2.Extensions;
using Piece2.Middleware;
using Piece2.Models;
using Piece2.Outbox;
using Piece2.Repositories;
using Piece2.Services;

var expectedUtcNow = new DateTimeOffset(
    2025, 2, 3, 4, 5, 6, TimeSpan.Zero).AddTicks(1234567);
var fixedClock = new FixedClock(expectedUtcNow);
var existingQuote = ((QuoteCreationResult.Success)
    Quote.Create("Existing author", "Existing text", createdBy: null, DateTime.UnixEpoch)).Value;
var collections = new InMemoryCollectionRepository();
var quotes = new ExistingQuoteRepository(existingQuote);

var builder = WebApplication.CreateBuilder();
builder.WebHost.UseUrls("http://127.0.0.1:0");
// AddInfrastructure validates JwtOptions at startup. No token is issued or checked here,
// so use test-only values with a random key.
// ServiceBusOptions is validated too. The blank namespace keeps Service Bus off. Both are set
// here because appsettings.json is found only when this runs from the API's own folder.
builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
{
    ["Jwt:SecretKey"] = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)),
    ["Jwt:Issuer"] = "Piece2.Tests",
    ["Jwt:Audience"] = "Piece2.Tests",
    ["ServiceBus:FullyQualifiedNamespace"] = "",
    ["ServiceBus:TopicName"] = "quote-events"
});
builder.Services.AddInfrastructure(builder.Configuration);
builder.Services.AddTransient<ExceptionHandlingMiddleware>();
// Collection mutations require quotes.write; authorization is not under test here,
// so the policy allows every caller.
builder.Services.AddAuthorization(options =>
    options.AddPolicy(Piece2.Authorization.Policies.QuotesWrite,
        policy => policy.RequireAssertion(_ => true)));
// Collections are owned by the caller's owner key, so every request runs as one fixed
// Internal user ("sub" issued by the test issuer); token validation is not under test here.
builder.Services.AddSingleton(
    new Piece2.Authorization.CallerIdentity("Piece2.Tests", []));

AssertLifetime<IClock>(builder.Services, ServiceLifetime.Singleton);
AssertLifetime<Piece2.Data.QuotesDbContext>(
    builder.Services, ServiceLifetime.Scoped);
AssertLifetime<IQuoteRepositories>(
    builder.Services, ServiceLifetime.Scoped);
AssertLifetime<ICollectionRepository>(
    builder.Services, ServiceLifetime.Scoped);
AssertLifetime<Piece2.Commands.CreateQuoteCommandHandler>(
    builder.Services, ServiceLifetime.Scoped);
AssertLifetime<Piece2.Queries.LatestQuotesQueryHandler>(
    builder.Services, ServiceLifetime.Scoped);
AssertLifetime<ExceptionHandlingMiddleware>(
    builder.Services, ServiceLifetime.Transient);

builder.Services.Replace(ServiceDescriptor.Singleton<IClock>(fixedClock));
builder.Services.Replace(
    ServiceDescriptor.Singleton<ICollectionRepository>(collections));
builder.Services.Replace(
    ServiceDescriptor.Singleton<IQuoteRepositories>(quotes));

await using var app = builder.Build();
app.UseMiddleware<ExceptionHandlingMiddleware>();
app.Use((context, next) =>
{
    context.User = new System.Security.Claims.ClaimsPrincipal(
        new System.Security.Claims.ClaimsIdentity(
            [new System.Security.Claims.Claim("sub", "clock-user", null, "Piece2.Tests")],
            authenticationType: "Test"));
    return next(context);
});
app.UseAuthorization();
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
    var createResponse = await client.PostAsJsonAsync(
        "/api/collections",
        new CreateCollectionRequest { Name = "Clock test" });
    Ensure(createResponse.StatusCode == HttpStatusCode.Created,
        "Expected collection creation to return 201.");

    var created = await createResponse.Content
        .ReadFromJsonAsync<CollectionResponse>()
        ?? throw new InvalidOperationException("Collection response was empty.");
    Ensure(created.OwnerId == "internal:clock-user",
        $"Expected the owner to come from the caller, got {created.OwnerId}.");

    var addResponse = await client.PostAsJsonAsync(
        $"/api/collections/{created.Id}/items",
        new AddCollectionItemRequest { QuoteId = existingQuote.Id });
    Ensure(addResponse.StatusCode == HttpStatusCode.NoContent,
        "Expected quote addition to return 204.");

    var collectionResponse = await client.GetAsync(
        $"/api/collections/{created.Id}");
    Ensure(collectionResponse.StatusCode == HttpStatusCode.OK,
        "Expected collection retrieval to return 200.");

    // Not CollectionResponse: its Quote has no public constructor, so JSON cannot be read into it.
    var result = await collectionResponse.Content
        .ReadFromJsonAsync<CollectionResult>()
        ?? throw new InvalidOperationException("Collection response was empty.");

    Ensure(result.Items.Count == 1, "Expected one collection item.");
    Ensure(result.Items[0].AddedAt == expectedUtcNow,
        $"Expected fixed timestamp {expectedUtcNow:O}, got {result.Items[0].AddedAt:O}.");
    Ensure(result.Items[0].QuoteId == existingQuote.Id,
        $"Expected quote ID {existingQuote.Id}, got {result.Items[0].QuoteId}.");

    var expectedQuote = new QuoteResult(
        existingQuote.Id, existingQuote.Author, existingQuote.Text);
    Ensure(result.Items[0].Quote == expectedQuote,
        $"Expected {expectedQuote}, got {result.Items[0].Quote?.ToString() ?? "null"}.");

    var blockedQuoteId = Guid.NewGuid();
    quotes.BlockLookup(blockedQuoteId);
    using var requestCancellation = new CancellationTokenSource();
    var pendingAdd = client.PostAsJsonAsync(
        $"/api/collections/{created.Id}/items",
        new AddCollectionItemRequest { QuoteId = blockedQuoteId },
        requestCancellation.Token);

    await quotes.LookupStarted.WaitAsync(TimeSpan.FromSeconds(5));
    requestCancellation.Cancel();

    try
    {
        using var response = await pendingAdd;
        throw new InvalidOperationException(
            $"Canceled request completed with HTTP {(int)response.StatusCode}.");
    }
    catch (OperationCanceledException)
    {
    }
    catch (HttpRequestException)
    {
    }

    Ensure(
        await quotes.CancellationObserved.WaitAsync(TimeSpan.FromSeconds(5)),
        "The quote repository did not observe request cancellation.");

    Console.WriteLine(
        "PASS: fixed clock timestamp flows through the endpoint; DI lifetimes are correct; endpoint cancellation reaches the repository.");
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

// The parts of the collection JSON checked above.
sealed record CollectionResult(List<CollectionItemResult> Items);

sealed record CollectionItemResult(Guid QuoteId, DateTimeOffset AddedAt, QuoteResult? Quote);

sealed record QuoteResult(Guid Id, string Author, string Text);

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

sealed class ExistingQuoteRepository(Quote existingQuote) : IQuoteRepositories
{
    private readonly TaskCompletionSource<bool> _lookupRelease =
        new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource<bool> _lookupStarted =
        new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource<bool> _cancellationObserved =
        new(TaskCreationOptions.RunContinuationsAsynchronously);
    private Guid? _blockedQuoteId;

    public Task LookupStarted => _lookupStarted.Task;

    public Task<bool> CancellationObserved => _cancellationObserved.Task;

    public void BlockLookup(Guid quoteId) =>
        _blockedQuoteId = quoteId;

    public Task<(List<Quote> items, int totalCount)> GetPagedAsync(
        int page, int size, CancellationToken ct) =>
        throw new NotSupportedException();

    public Task<Quote> AddAsync(Quote quote, OutboxMessage outboxMessage, CancellationToken ct) =>
        throw new NotSupportedException();

    public async Task<Quote?> GetByIdAsync(Guid id, CancellationToken ct)
    {
        if (id == _blockedQuoteId)
        {
            _lookupStarted.TrySetResult(true);

            try
            {
                await _lookupRelease.Task.WaitAsync(ct);
            }
            catch (OperationCanceledException)
            {
                _cancellationObserved.TrySetResult(ct.IsCancellationRequested);
                throw;
            }
        }

        return id == existingQuote.Id ? existingQuote : null;
    }

    // Like the real repository: null when no ids are given, otherwise only the quotes that exist.
    public Task<List<Quote>?> GetByIdsAsync(IEnumerable<Guid> quoteIds, CancellationToken ct)
    {
        if (quoteIds is null || !quoteIds.Any())
            return Task.FromResult<List<Quote>?>(null);

        List<Quote> found = quoteIds.Contains(existingQuote.Id) ? [existingQuote] : [];

        return Task.FromResult<List<Quote>?>(found);
    }

    public Task UpdateAsync(Quote quote, CancellationToken ct) =>
        throw new NotSupportedException();

    public Task<bool> DeleteAsync(Guid id, CancellationToken ct) =>
        throw new NotSupportedException();
}
