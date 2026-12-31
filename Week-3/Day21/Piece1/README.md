# Day 21: HybridCache + Redis with Stampede Protection

## 1. Overview

The Quotes API (`Day3/Piece2`, .NET 11 and EF Core 11) now caches its pages of quotes with .NET `HybridCache`. Redis can be added as a second, shared cache level.

With 32 concurrent connections, caching nearly doubled throughput and cut SQL commands from 4,814 to 2.

The code is in [`Day3/Piece2/Caching`](../../../Day3/Piece2/Caching):

| File | Role |
|---|---|
| `QuotesCachingExtensions.cs` | Registers HybridCache and, if configured, Redis |
| `QuotesPageQueryService.cs` | Reads a page through the cache |
| `CacheInvalidationService.cs` | Clears cached pages after a write |
| `QuotesCacheVersion.cs` | Holds the version number used in cache keys |

## 2. Problem being solved

Without a cache, every `GET /api/quotes` request runs two SQL queries: a `COUNT` for the total and a query for the page itself. Many users asking for the same page repeat the same work.

A simple cache leaves a second problem, the **cache stampede**: when a popular entry is missing or expires, many requests miss at the same moment and all query the database together.

## 3. How HybridCache works (L1 and L2)

```text
Request -> L1: application memory -> L2: Redis (optional) -> SQL database
```

| Level | Where | Benefit |
|---|---|---|
| L1 | Memory of the running application | Fastest; lost when the application stops |
| L2 | Redis | Survives an application restart |

HybridCache checks each level in order and stops at the first hit. After a database load, it stores the page for later requests.

Redis is optional. Without a Redis connection string, the application uses memory caching only.

## 4. Cache keys and expiration

Each combination of page number and page size has its own entry:

```text
quotes:v{version}:page:{page}:size:{size}
```

For example, `quotes:v0:page:1:size:20`. In Redis, keys also start with `piece2:`.

Entries expire after **60 seconds** in both levels. Page and size are validated before the cache is used, so invalid values never create entries.

## 5. Stampede protection

Pages are read with HybridCache's `GetOrCreateAsync`. If several requests in one application miss on the same key, one loads the page and the others wait for its result.

Test: 32 simultaneous requests for the same previously uncached page (`GET /api/quotes?page=2&size=20`).

| Result | Value |
|---|---:|
| Successful HTTP responses | 32 |
| Failed responses | 0 |
| SQL commands | 2 |

The 2 commands are one `COUNT` query and one page query: a single database load served all 32 requests. Evidence: [stampede-results.txt](stampede-results.txt) and [screenshot](screenshots/03-stampede-protection.png).

## 6. Cache invalidation

After a quote is successfully created, updated or deleted, the application:

1. **Increases the cache version**, so new requests use new keys.
2. **Removes the `quotes` tag**, which invalidates all cached quote pages.

The version covers a timing problem. A page load that started before the write could finish afterwards and store old data. That data goes under the old version's key, which newer requests no longer read.

The version is process-local: it is held in memory and protects one running application, not several instances together.

If invalidation fails, the error is logged and the write still succeeds. Old entries then remain stored until they expire.

## 7. Performance comparison

Both benchmarks used Bombardier against a Release build in the Production environment, with 32 concurrent connections for about 30 seconds, calling `GET /api/quotes?page=1&size=20`.

| Metric | Cache OFF | Cache ON | Change |
|---|---:|---:|---:|
| Successful requests | 2,405 | 4,709 | 1.96× |
| Throughput | 79.02 req/s | 155.63 req/s | about 1.97× |
| Mean latency | 402 ms | 204 ms | about 49% lower |
| p99 latency | 1,938 ms | 360 ms | about 81% lower |
| SQL database commands | 4,814 | 2 | about 99.96% lower |

p99 latency is the time within which 99% of requests finished, so it shows how slow the slowest requests were.

**Reading the numbers**

- **Latency unit:** the Bombardier JSON files store latency in microseconds. Divide by 1,000 to get milliseconds: `402119` is 402 ms.
- **SQL commands:** these come from SQL Server's cumulative `Batch Requests/sec` counter, as the difference between readings. It covers the whole SQL Server instance, not only this application, so other activity can add to it.

Evidence: [baseline-release.json](baseline-release.json) and [screenshot](screenshots/01-baseline-without-cache.png) (cache OFF); [cached-release.json](cached-release.json) and [screenshot](screenshots/02-cached-hybridcache-redis.png) (cache ON).

## 8. Redis integration test evidence

The tests start a temporary Redis container, so Docker must be running. They use SQLite, so SQL Server is not needed. From the repository root:

```powershell
dotnet test Day3/Piece2/Quotes.Tests.Integration --filter "FullyQualifiedName~RedisQuotesCacheTests"
```

Result:

```text
Passed! - Failed: 0, Passed: 4, Skipped: 0, Total: 4
Duration: 10 s
```

The four tests check that:

- a second read is a cache hit, and a **restarted application reuses the page from Redis** without a database load;
- 50 concurrent misses cause one database load;
- creates, updates and deletes are visible to the next read;
- a write also invalidates the page stored in Redis.

Evidence: [redis-tests.txt](redis-tests.txt).

## 9. How to run locally

You need the .NET 11 SDK, and Docker if you want Redis. By default the application uses a local SQLite database, so these steps do not reproduce the SQL Server benchmark.

**1. Start Redis (optional)**

```powershell
docker run --rm -d --name quotes-redis -p 6379:6379 redis:7-alpine
```

**2. Configure and start the API**

Run everything in the same PowerShell window, from the repository root:

```powershell
cd Day3/Piece2

# Required: a random key for signing tokens
$bytes = New-Object byte[] 32
$rng = [System.Security.Cryptography.RandomNumberGenerator]::Create()
$rng.GetBytes($bytes)
$rng.Dispose()
$env:Jwt__SecretKey = [Convert]::ToBase64String($bytes)

# Optional: leave this out to use memory caching only
$env:ConnectionStrings__Redis = "localhost:6379"

dotnet run
```

**3. Request a page from a second window**

```powershell
Invoke-RestMethod "http://localhost:5103/api/quotes?page=1&size=20"
```

**4. Check Redis**

Run this within 60 seconds of the request, before the entry expires:

```powershell
docker exec quotes-redis redis-cli KEYS "piece2:quotes:*"
```

**Settings**

| Setting | Environment variable | Default |
|---|---|---|
| `ConnectionStrings:Redis` | `ConnectionStrings__Redis` | Not set (memory only) |
| `QuotesCache:Enabled` | `QuotesCache__Enabled` | `true`; `false` turns page caching off |

Stop Redis with `docker stop quotes-redis`.

## 10. Conclusion

- **Faster:** throughput rose about 1.97× and p99 latency fell about 81%.
- **Less database work:** SQL commands fell from 4,814 to 2 in the benchmark.
- **Stampede-safe:** 32 simultaneous requests for an uncached page needed one database load.
- **Fresh after writes:** creates, updates and deletes invalidate cached pages.
- **Flexible:** Redis keeps pages across restarts, and the application still works without it.
