# EF Core: Tracking vs No-Tracking Queries

This project measures how much EF Core's change tracking costs when we only want to **read** data.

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

## Run it yourself

```powershell
cd Day10/Piece1
dotnet run -c Release
```

Use `Release`, because BenchmarkDotNet needs optimised code for reliable results. A new run overwrites the saved report, and your numbers will differ.
