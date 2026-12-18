```

BenchmarkDotNet v0.16.0-preview.2, Windows 11 (10.0.26300.10251)
AMD Ryzen 5 5625U with Radeon Graphics 2.30GHz, 1 CPU, 12 logical and 6 physical cores
Memory: 7.34 GB Total, 0.86 GB Available
.NET SDK 11.0.101
  [Host]     : .NET 11.0.1 (11.0.1, 11.0.126.57004), X64 RyuJIT x86-64-v3
  DefaultJob : .NET 11.0.1 (11.0.1, 11.0.126.57004), X64 RyuJIT x86-64-v3


```
| Method     | Mean     | Error    | StdDev    | Ratio | RatioSD | Gen0      | Gen1      | Gen2     | Allocated | Alloc Ratio |
|----------- |---------:|---------:|----------:|------:|--------:|----------:|----------:|---------:|----------:|------------:|
| Tracking   | 39.04 ms | 3.880 ms | 11.441 ms |  1.00 |    0.00 | 1312.5000 | 1062.5000 | 437.5000 |   9.11 MB |        1.00 |
| NoTracking | 13.50 ms | 0.821 ms |  2.421 ms |  0.38 |    0.13 |  515.6250 |  328.1250 | 109.3750 |    3.8 MB |        0.42 |
