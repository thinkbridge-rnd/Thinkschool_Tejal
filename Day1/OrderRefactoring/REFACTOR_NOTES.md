# Refactoring Notes – Order API

## Objective

The purpose of this exercise is to analyze the existing legacy Order API, identify code smells, understand their consequences, and plan improvements before refactoring.

## Identified Code Smells

### 1. Null Reference Vulnerability
- **Location:** Customer lookup.
- **Problem:** `c.Name` is accessed before checking whether `c` is null.
- **Consequence:** A missing customer can cause a NullReferenceException.
- **Planned Fix:** Check for null before accessing customer properties.

### 2. Off-by-One Error
- **Location:** Order item subtotal calculation.
- **Problem:** The loop starts at index 1 instead of index 0.
- **Consequence:** The first order item's price is excluded from the subtotal.
- **Planned Fix:** Start iteration at index 0 or use a suitable collection operation.

### 3. Large Controller Action
- **Location:** `Post()` action.
- **Problem:** One action contains validation, business rules, calculations, and database operations.
- **Consequence:** Difficult to understand, maintain, and test.
- **Planned Fix:** Separate responsibilities into Controller, Service, and Repository layers.

### 4. Business Logic Inside Controller
- **Location:** `Post()` action.
- **Problem:** Discount, tax, shipping, and credit-limit calculations are implemented directly in the controller.
- **Consequence:** Business rules are tightly coupled to HTTP request handling.
- **Planned Fix:** Move business logic into an OrderService.

### 5. Synchronous Database Operations
- **Location:** Customer, product, and order queries.
- **Problem:** Synchronous EF Core methods are used inside an async action.
- **Consequence:** Database operations block request threads.
- **Planned Fix:** Use asynchronous EF Core methods.

### 6. Empty Catch Blocks
- **Location:** Multiple try-catch blocks.
- **Problem:** Exceptions are caught and silently ignored.
- **Consequence:** Errors become difficult to detect and debug.
- **Planned Fix:** Remove unnecessary try-catch blocks or handle specific exceptions with logging.

### 7. Weak Response Typing
- **Location:** `Post()` return type.
- **Problem:** The action returns `Task<object>`.
- **Consequence:** The API response contract is unclear.
- **Planned Fix:** Use typed HTTP responses.

### 8. Repeated Database Queries
- **Location:** Product and customer lookups.
- **Problem:** The same data is queried multiple times.
- **Consequence:** Unnecessary database work and slower request processing.
- **Planned Fix:** Retrieve required data efficiently and reuse it.

### 9. Multiple SaveChanges Calls
- **Location:** Order creation and stock updates.
- **Problem:** Database changes are saved separately throughout the action.
- **Consequence:** Partial updates can leave order data inconsistent if a later operation fails.
- **Planned Fix:** Use a database transaction and save related changes together.

### 10. Hard-coded Business Values
- **Location:** Discount, tax, and shipping calculations.
- **Problem:** Values such as 18% tax and shipping charges are embedded directly in the code.
- **Consequence:** Business rule changes require code modifications.
- **Planned Fix:** Centralize business rules and use configuration where appropriate.

### 11. Missing Cancellation Support
- **Location:** Controller action and database operations.
- **Problem:** No CancellationToken is passed into database operations.
- **Consequence:** Database work cannot respond to request cancellation through a cancellation token.
- **Planned Fix:** Accept and propagate CancellationToken throughout the async flow.

### 12. Unsafe SQL Construction
- **Location:** Audit log insertion.
- **Problem:** SQL is constructed using string concatenation.
- **Consequence:** Can expose the application to SQL injection.
- **Planned Fix:** Use parameterized SQL or an appropriate EF Core approach.

## Refactoring Plan

1. Keep the controller responsible for HTTP requests and responses.
2. Move order business rules into OrderService.
3. Move database operations into OrderRepository.
4. Register dependencies using Dependency Injection.
5. Use asynchronous database operations with CancellationToken.
6. Introduce appropriate validation and typed responses.
7. Handle exceptions properly and add structured logging.
8. Add three unit tests and one integration test using WebApplicationFactory.

## Testing Plan

### Unit Tests
1. Verify that an invalid customer ID throws OrderValidationException.
2. Verify that a missing customer throws CustomerNotFoundException.
3. Verify that a valid order is created successfully, including correct calculations and stock updates.

### Integration Test
- Verify the POST /api/orders endpoint using WebApplicationFactory.
- Confirm that a valid request returns HTTP 201 Created.
- Use an isolated in-memory SQLite database.