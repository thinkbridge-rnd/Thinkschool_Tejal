# EF Core: Tracking, Projection and Client-Side Evaluation

This project looks at three ways to make EF Core read queries cheaper:

- **Sections 1–8:** skip change tracking with `AsNoTracking()`.
- **Section 10:** select only the columns we need.
- **Section 11:** filter in the database, not in our application.

## Tracking vs no-tracking

The benchmark measures how much EF Core's change tracking costs when we only want to **read** data.

**Result:** reading 10,000 rows with `AsNoTracking()` was about **2.89 times faster** and allocated about **58% less memory** than the same query with tracking.

## 1. The problem

By default, when a query returns entities, EF Core assumes we might change them and save them later. It does extra work for every entity to make that possible.

If we only display the data, that work is wasted. For a few rows it hardly matters. For thousands of rows, it adds time and memory.

## 2. How change tracking works

Every `DbContext` has a **Change Tracker**. When a tracking query returns an entity, EF Core:

1. Checks whether the context already tracks an entity with the same key. If it does, EF Core returns that existing object. This is called **identity resolution**.
2. Otherwise, creates the entity object and starts tracking it.
3. Keeps a **snapshot** of its original property values.
4. Gives it a state, which starts as `Unchanged`.

When we call `SaveChangesAsync()`, EF Core compares the current values with the snapshot. It then generates SQL for whatever changed.

```csharp
// Example only, not part of this project
var quote = await context.Quotes.FirstAsync(q => q.Id == 1); // Unchanged
quote.Text = "Updated text";
await context.SaveChangesAsync(); // EF Core detects the change and runs an UPDATE
```

| State | Meaning | What `SaveChanges` does |
|---|---|---|
| `Unchanged` | Same as when it was loaded | Nothing |
| `Modified` | One or more values changed | `UPDATE` |
| `Added` | New entity | `INSERT` |
| `Deleted` | Marked for removal | `DELETE` |
| `Detached` | Not tracked by this context | Nothing |

## 3. What `AsNoTracking()` does

`AsNoTracking()` tells EF Core to create the entities but not track them.

```csharp
var quotes = await context.Quotes
    .AsNoTracking()
    .ToListAsync();
```

EF Core still runs the query and creates the objects. It skips the tracking entries, the snapshots and the identity lookups, which saves time and memory.

There is a trade-off: if we change one of these objects and call `SaveChangesAsync()`, **nothing is saved and no error is shown**, because the context doesn't know about the object.

## 4. Comparison

| | Tracking (default) | `AsNoTracking()` |
|---|---|---|
| Entities are added to the Change Tracker | Yes | No |
| Original values are kept | Yes | No |
| `SaveChanges` detects edits automatically | Yes | No |
| Same key returns the same object | Yes | No, duplicates are possible |
| Cost per entity | Higher | Lower |
| Best for | Reading, then updating | Reading only |

If a no-tracking query needs to return one object per key, for example when it includes related data, use `AsNoTrackingWithIdentityResolution()`.

## 5. When to use each one

**Use tracking when we will change the data:**

- Load a quote, edit its text and save it.
- Load an entity and delete it.
- Load an order with its items and update several of them together.

**Use no-tracking when we will only read the data:**

- `GET` endpoints that return a list or a single item.
- Reports, dashboards and exports.
- Search results.

Queries that select only certain values into a DTO, such as `.Select(q => new QuoteDto(q.Id, q.Text))`, are not tracked anyway because they return no entities.

## 6. The benchmark

### Setup

The code is in [QuoteReadBenchmark.cs](QuoteReadBenchmark.cs) and uses [BenchmarkDotNet](https://benchmarkdotnet.org/).

- **Database:** in-memory SQLite.
- **Data:** 10,000 `Quote` rows, each with an `Id`, `Author` and `Text`. They are inserted before measuring starts.
- **Each measurement:** creates a new `DbContext`, reads all 10,000 rows with `ToListAsync()` and returns the count.
- **The only difference:** one method calls `AsNoTracking()` and the other doesn't.

Using a new `DbContext` each time means the Change Tracker always starts empty, so both methods start from the same point.

### Results

| Metric | Tracking | No-Tracking |
|---|---|---|
| Mean time | 39.04 ms | 13.50 ms |
| Memory allocated | 9.11 MB | 3.80 MB |

Environment: AMD Ryzen 5 5625U, 7.34 GB RAM, Windows 11, .NET 11.0.1, EF Core 11.0.0.

Full report: [QuoteReadBenchmark-report-github.md](BenchmarkDotNet.Artifacts/results/Piece1.Benchmarks.QuoteReadBenchmark-report-github.md)

## 7. What we learned

- **No-tracking was about 2.89 times faster** (39.04 ÷ 13.50).
- **It allocated about 58% less memory**, 3.80 MB instead of 9.11 MB. It also caused fewer garbage collections.
- **The query result is the same size.** Both methods read the same 10,000 rows, so the difference comes from tracking.

### How far can we trust these numbers?

- **The timings varied between runs.** The standard deviation was 11.44 ms for tracking and 2.42 ms for no-tracking. BenchmarkDotNet also warned that both sets of timings seemed to form two groups. Only 0.86 GB of memory was free at the time, which may have contributed. Treat 2.89 as an estimate, not an exact figure.
- **The report shows a ratio of 0.38, not 0.35.** BenchmarkDotNet averages the ratios of individual measurements, while 2.89 comes from dividing the two averages.
- **An in-memory database has no network or disk delay.** With a real database server, those delays are added to both methods, so the relative difference would usually be smaller.
- **Results depend on the workload.** The number of rows, the size of the entities, related data and hardware all matter. With only a few rows, the difference may be too small to notice.

## 8. Conclusion

The main question is: **will we modify the entities we just loaded?**

- **Yes:** use tracking, so EF Core can detect and save the changes.
- **No:** use `AsNoTracking()`, because the tracking work has no benefit.

Choose based on what the code needs to do first. The performance gain is a bonus of making the right choice for read-only queries.

## 9. See the SQL that EF Core generates

[AppDbContext.cs](Data/AppDbContext.cs) uses `LogTo(Console.WriteLine)` to print each SQL command.

- **Logging applies only to the fallback database**, `quotes.db`. The benchmark supplies its own options, so its timings are not affected.
- **Real parameter values appear only in Development.** In any other environment, or if `DOTNET_ENVIRONMENT` is not set, they are shown as `?`.

The queries below are in [QueryDemo.cs](QueryDemo.cs). All SQL was copied from the log of a real run against 10,000 quotes.

## 10. Whole entity vs DTO projection

Suppose we need a list that shows only each quote's `Id` and `Author`.

### Original: load the whole entity

```csharp
List<Quote> quotes = await context.Quotes
    .AsNoTracking()
    .OrderBy(q => q.Id)
    .ToListAsync();
```

```sql
SELECT "q"."Id", "q"."Author", "q"."Text"
FROM "Quotes" AS "q"
ORDER BY "q"."Id"
```

### Projection: load only what the list needs

[QuoteSummaryDto](Dtos/QuoteSummaryDto.cs) contains just those two values.

```csharp
List<QuoteSummaryDto> quotes = await context.Quotes
    .OrderBy(q => q.Id)
    .Select(q => new QuoteSummaryDto(q.Id, q.Author))
    .ToListAsync();
```

```sql
SELECT "q"."Id", "q"."Author"
FROM "Quotes" AS "q"
ORDER BY "q"."Id"
```

### Comparison

Both queries return the same `Id` and `Author` values in the same order.

| | Whole entity | DTO projection |
|---|---|---|
| Columns selected | `Id`, `Author`, `Text` | `Id`, `Author` |
| Rows | 10,000 | 10,000 |
| Characters of text loaded | 437,798 | 108,894 |
| Objects created | `Quote` entities | `QuoteSummaryDto` objects |

### Why projection helps

- **Less data is read and transferred.** Leaving out `Text` removed about 75% of the characters loaded.
- **No entities are created.** EF Core builds the small DTO directly, so no memory is spent on `Text` values that nobody uses.
- **Nothing is tracked**, because a DTO is not an entity. `AsNoTracking()` is not needed.

`Quote` has only three properties, so here projection removes just one column. That column holds most of the text, which is why the saving is still large. With a wide table or large text and binary columns, projection matters even more. If a page needs every column, it saves little.

## 11. Client-side evaluation

Client-side evaluation means that our application does work the database could have done. Here we need the quotes by one author.

### The mistake: filtering after `ToListAsync()`

```csharp
List<Quote> allQuotes = await context.Quotes
    .AsNoTracking()
    .ToListAsync();

List<Quote> matches = allQuotes
    .Where(q => q.Author == author)
    .ToList();
```

```sql
SELECT "q"."Id", "q"."Author", "q"."Text"
FROM "Quotes" AS "q"
```

**How to spot it:** the SQL has no `WHERE`. `ToListAsync()` runs the query immediately and returns a normal `List<Quote>`. The `Where()` after it is ordinary C# running on that list, so EF Core never sees the filter. `ToList()` and `AsEnumerable()` cause the same problem when they come before the filter.

### The fix: filter before `ToListAsync()`

```csharp
List<Quote> matches = await context.Quotes
    .AsNoTracking()
    .Where(q => q.Author == author)
    .ToListAsync();
```

```sql
SELECT "q"."Id", "q"."Author", "q"."Text"
FROM "Quotes" AS "q"
WHERE "q"."Author" = @author
```

`@author` is a parameter. The log shows `@author='Author 9999'` in Development and `@author='?'` in Production.

### Comparison

| | Filter in memory | Filter in SQL |
|---|---|---|
| `WHERE` in the SQL | No | Yes |
| Rows loaded | 10,000 | 1 |
| Rows needed | 1 | 1 |
| Where the filter runs | Our application | The database |

### Performance implications

- **The mistake gets worse as the table grows.** It loads every row each time, even to find one.
- **With a remote database,** all those rows would also cross the network.
- **The fix loads only matching rows.** SQLite still has to check every row here, because `Author` has no index. An index could reduce that work too, but only when the filter is in the SQL.

### EF Core does not hide every mistake

EF Core did not choose to filter in memory above. Our code did, by calling `ToListAsync()` too early.

If a server-side `Where()` contains something EF Core cannot translate, it **throws an exception** instead of quietly loading the whole table:

```csharp
.Where(q => IsLong(q.Text)) // IsLong is our own C# method
```

```text
InvalidOperationException: The LINQ expression 'DbSet<Quote>()
    .Where(q => QueryDemo.IsLong(q.Text))' could not be translated.
```

(The message is shortened here.) It suggests adding `ToList()` or `AsEnumerable()`, but doing that before the filter brings back the first mistake. It is better to use an expression that EF Core can translate, such as `q.Text.Length > 32`.

The final `Select()` is an exception to this rule: EF Core may run parts of it in our application.

### What we did not measure

This demo counts rows and characters, not time. The milliseconds in the log are not a fair comparison, because each query runs once and the time spent reading the rows is not included.

## Run it yourself

### SQL demos

```powershell
cd Day10/Piece1
$env:DOTNET_ENVIRONMENT = "Development" # show real parameter values
dotnet run -- --queries                 # sections 10 and 11
dotnet run -- --sql                     # one simple lookup
Remove-Item Env:DOTNET_ENVIRONMENT
```

If `quotes.db` is missing or its table is empty, `--queries` adds 10,000 sample quotes. It never changes existing rows. With fresh data, the whole-entity query loads 437,788 characters instead of 437,798, because one quote had been edited in the database used above.

### Benchmark

```powershell
cd Day10/Piece1
dotnet run -c Release
```

Use `Release`, because BenchmarkDotNet needs optimised code for reliable results. A new run overwrites the saved report, and your numbers will differ.
