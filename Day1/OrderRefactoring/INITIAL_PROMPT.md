Generate a deliberately bad legacy ASP.NET Core 10 controller-based Web API file named OrderController.cs.

Requirements:

1. Approximately 300 lines of C# code.
2. One giant POST /api/orders action containing all business logic, EF Core database access, validation, calculations and HTTP response construction.
3. Exactly four empty catch { } blocks that swallow exceptions.
4. Synchronous EF Core calls inside an async action, such as FirstOrDefault(), ToList() and SaveChanges().
5. Return object instead of strongly typed responses.
6. No service or repository layer.
7. No automated tests.
8. Include an off-by-one bug.
9. Include a possible null reference exception.
10. Include duplicated code, magic numbers, deeply nested conditions, poor naming and inefficient database queries.
11. Implement realistic order processing involving customers, products, stock checking, discounts, order items and saving orders.
12. Use EF Core and ASP.NET Core 10.
13. Make the code compilable as far as reasonably possible.
14. Do not refactor, fix or explain the problems.
15. Keep all intentional code smells in the generated output.

Generate only the original legacy code. Do not produce a refactored implementation.