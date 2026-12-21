# Day 3 – Piece 2: Quotes API with Permissions and Ownership

## 1. Project Overview

This project implements a Quotes API that supports two authentication providers:

- **Internal JWT authentication** – for users authenticated by our application.
- **Microsoft Entra ID authentication** – for users authenticated through Microsoft Entra ID.

The API supports three permission levels:

- **Reader** – can view quotes.
- **Creator** – can create quotes and modify or delete their own quotes.
- **Admin** – can create, modify, and delete any quote.

The main objective is to ensure that users can perform only the operations allowed by their permissions and that quote ownership is verified securely on the server.

### Technologies Used

- C#
- ASP.NET Core Web API
- Entity Framework Core
- SQLite
- JWT Bearer Authentication
- Microsoft Entra ID
- ASP.NET Core Authorization Policies
- xUnit and Integration Testing

---

## 2. User-wise Functionality

| Functionality | Reader | Creator | Admin |
|---|---|---|---|
| View all quotes | Yes | Yes | Yes |
| View a quote | Yes | Yes | Yes |
| Create a quote | No | Yes | Yes |
| Update own quote | No | Yes | Yes |
| Update another user's quote | No | No | Yes |
| Delete own quote | No | Yes | Yes |
| Delete another user's quote | No | No | Yes |

### Reader

A Reader has no quote-writing permissions.

- Can access public GET endpoints.
- Cannot create quotes.
- Cannot update quotes.
- Cannot delete quotes.

### Creator

A Creator has the `quotes.write` permission.

- Can view quotes.
- Can create new quotes.
- Can update their own quotes.
- Can delete their own quotes.
- Cannot modify or delete another user's quote.

### Admin

An Admin has both permissions:

- `quotes.write`
- `quotes.admin`

An Admin can view, create, update, and delete quotes regardless of ownership.

**Important:** Admin permission alone is not enough to access write endpoints. The endpoint requires `quotes.write`, and the resource authorization handler checks `quotes.admin` to allow access to any quote.

---

## 3. Permission Implementation

We use two permissions:

| Permission | Purpose |
|---|---|
| `quotes.write` | Allows access to create, update, and delete operations. |
| `quotes.admin` | Allows modification and deletion of any quote, regardless of ownership. |

Permissions for internal users are stored in the database.

The `User` model owns a collection of permissions. Entity Framework Core maps these permissions to the `UserPermissions` table.

The table uses a composite key:

- `UserId`
- `Name`

This prevents duplicate permission entries for the same user.

### How Permissions Are Used

**Internal users:**

1. Permissions are stored in the database.
2. When an internal JWT is generated, the user's permissions are loaded.
3. Permissions are added to the token as a space-separated `scope` claim.
4. The API reads the claim after validating the token.
5. Authorization handlers check whether the required permission exists.

**Entra ID users:**

1. Entra ID authenticates the user.
2. The API validates the Entra token.
3. Application roles are read from the `roles` claim.
4. The authorization handler checks the required role.

---

## 4. Authentication Flow

The API supports both Internal JWT and Entra ID authentication.

```text
                 Incoming API Request
                         |
                         v
                  Bearer Access Token
                         |
                         v
                 Smart Authentication
                         |
             +-----------+-----------+
             |                       |
             v                       v
       Internal JWT              Entra ID JWT
             |                       |
             v                       v
      Internal Validation      Entra Validation
             |                       |
             v                       v
       Read scope claim         Read roles claim
             |                       |
             +-----------+-----------+
                         |
                         v
                  CallerIdentity
                         |
                         v
                Authorization Policies
                         |
                         v
                   API Endpoint
```

### Internal JWT Authentication

Internal users authenticate through the application's own authentication flow.

The token contains:

- User identity.
- Issuer information.
- Permission information in the `scope` claim.
- Token expiration information.

`JwtTokenService` generates the internal JWT.

When a refresh token is used, the application reloads the user and their permissions from the database before generating a new access token.

This ensures that newly issued tokens reflect the user's current database permissions.

### Entra ID Authentication

External users authenticate through Microsoft Entra ID.

The API reads:

- `iss` – identifies the token issuer.
- `oid` – identifies the Entra user.
- `roles` – contains application roles assigned to the user.

The Entra token's `scp` claim and `access_as_user` scope are used for delegated-access validation. They are not treated as quote-writing permissions.

The API uses the Entra `roles` claim for quote permissions.

---

## 5. Caller Identity and Security

`CallerIdentity.cs` determines the authenticated user's identity and permissions based on the validated token issuer.

### Internal Identity

For internal tokens:

- User identity is read from `sub` or its mapped NameIdentifier claim.
- Permissions are read from `scope`.
- The ownership key uses the prefix `internal:`.

Example:

```text
internal:user-id
```

### Entra Identity

For Entra tokens:

- User identity is read from `oid`.
- Permissions are read from `roles`.
- The ownership key uses the prefix `entra:`.

Example:

```text
entra:object-id
```

### Why Are the Prefixes Important?

Internal users and Entra users may have different identity values.

Using separate prefixes prevents an internal identity from accidentally matching an Entra identity.

The application also ignores permission claims from the wrong issuer:

- Internal tokens use `scope`, not `roles`.
- Entra tokens use `roles`, not `scope`.
- Unknown issuers are not trusted.

---

## 6. Quote Ownership Implementation

Each quote contains a `CreatedBy` property that identifies the user who created it.

### How Ownership Is Assigned

When a Creator sends a POST request:

1. The API authenticates the request.
2. It identifies the caller through `CallerIdentity`.
3. It generates the ownership key from the validated identity.
4. It assigns that value to `CreatedBy`.
5. It saves the quote.

The client cannot choose the owner by sending a `CreatedBy` value in the request body.

`CreatedBy` is also marked with `JsonIgnore`, so it is not exposed through normal JSON serialization.

### How Ownership Is Checked

When a user updates or deletes a quote:

1. The API loads the requested quote.
2. It identifies the current caller.
3. It checks whether the caller has the admin permission.
4. If the caller is not an admin, it compares the caller's ownership key with the quote's `CreatedBy`.
5. The operation is allowed only if the ownership check succeeds.

### Existing Quotes Without an Owner

Older quotes may have `CreatedBy = null`.

These quotes cannot be modified or deleted by Creators because there is no owner to match.

Only an Admin can modify or delete these quotes.

---

## 7. Authorization Policies and Handlers

Authorization is implemented using ASP.NET Core authorization policies and custom authorization handlers.

### PermissionRequirement

`PermissionRequirement.cs` checks whether the authenticated caller has a particular permission.

It is used for permission-based authorization, such as `quotes.write`.

### QuoteOwnerOrAdminRequirement

`QuoteOwnerOrAdminRequirement.cs` performs resource-based authorization.

It checks:

- Whether the caller has `quotes.admin`.
- Otherwise, whether the caller owns the requested quote.

The Admin permission bypasses the ownership check.

### Policies

`Policies.cs` defines:

- `quotes.write`
- `quotes.admin`
- `QuoteOwnerOrAdmin`

The policies and their handlers are registered in the application startup configuration.

### Why Do We Need Both Permission and Ownership Checks?

Permission and ownership solve different problems.

- Permission answers: **Can this user perform write operations?**
- Ownership answers: **Can this user modify this particular quote?**

A Creator must pass both checks before modifying or deleting a quote.

An Admin must have write permission and admin permission to modify or delete any quote.

---

## 8. Request Authorization Flow

For a PUT or DELETE request, the flow is:

```text
             Incoming PUT / DELETE Request
                         |
                         v
                Authenticate Token
                         |
                         v
               Check quotes.write
                         |
                  +------+------+
                  |             |
                Failed        Passed
                  |             |
                  v             v
                 403       Load Quote
                                |
                         +------+------+
                         |             |
                       Missing       Found
                         |             |
                         v             v
                        404    Resource Authorization
                                      |
                               +------+------+
                               |             |
                             Allowed       Denied
                               |             |
                               v             v
                         Perform Action    403
                               |
                               v
                         Return Response
```

The endpoint first checks the write permission. It then loads the quote and performs resource-based authorization.

A user cannot bypass ownership checks simply by knowing another quote's ID.

---

## 9. API Operations

| HTTP Method | Operation | Authorization |
|---|---|---|
| GET | Retrieve quotes | Public |
| GET | Retrieve a quote | Public |
| POST | Create a quote | `quotes.write` |
| PUT | Update a quote | `quotes.write` + ownership or admin check |
| DELETE | Delete a quote | `quotes.write` + ownership or admin check |
| POST | Create a collection | `quotes.write` |
| GET | Retrieve a collection | Public |
| POST | Add a quote to a collection | `quotes.write` |
| DELETE | Remove a quote from a collection | `quotes.write` |

Refer to `QuoteEndpoints.cs`, `CollectionEndpoints.cs` and `QuotesApi.http` for the exact routes and request formats.

### Expected Responses

| Scenario | HTTP Status |
|---|---|
| Successful quote creation | 201 Created |
| Successful quote update | 200 OK |
| Successful quote deletion | 204 No Content |
| Quote not found | 404 Not Found |
| User does not have write permission | 403 Forbidden |
| User does not own the quote | 403 Forbidden |
| Invalid or forged token | 401 Unauthorized |

GET endpoints remain public and do not require the new write permissions.

### Update Request

The update request contains only the editable quote fields:

- Author
- Text

The API does not accept ownership information from the client.

The repository update operation marks only the editable properties as modified. This protects the quote's ownership information from being overwritten during an update.

---

## 10. Database Changes

Two important database changes were introduced.

### UserPermissions Table

The `UserPermissions` table stores permissions belonging to internal users.

Entity Framework Core uses `OwnsMany` to map the permissions collection.

The composite key is:

```text
(UserId, Name)
```

The relationship uses cascade deletion.

Migration:

```text
AddUserPermissions
```

### Quote CreatedBy Column

The Quotes table now contains a nullable `CreatedBy` column.

It is nullable to support existing quotes created before ownership tracking was introduced.

Migration:

```text
AddQuoteCreatedBy
```

---

## 11. Development Users

The development seeder creates users with different permission levels.

| Development User | Permissions | Access |
|---|---|---|
| Reader | None | GET only |
| Creator | `quotes.write` | GET, POST, own PUT/DELETE |
| Admin | `quotes.write`, `quotes.admin` | GET, POST, any PUT/DELETE |
| `test@piece7.local` | None | GET only for this feature |

Development credentials are documented in `Credential.md`.

These seeded users are intended for local development and testing, not production use.

---

## 12. Important Files and Their Responsibilities

| File | Responsibility |
|---|---|
| `Models/Permissions.cs` | Defines available permission names. |
| `Models/User.cs` | User model and owned permissions collection. |
| `Models/UserPermission.cs` | Permission data model. |
| `Authorization/CallerIdentity.cs` | Reads trusted identity and permission claims based on issuer. |
| `Authorization/PermissionRequirement.cs` | Checks whether a caller has a required permission. |
| `Authorization/QuoteOwnerOrAdminRequirement.cs` | Checks quote ownership or admin permission. |
| `Authorization/Policies.cs` | Defines authorization policies. |
| `JwtTokenService.cs` | Generates internal JWT tokens with permission claims. |
| `DevelopmentUserSeeder.cs` | Seeds development users and their permissions. |
| `QuoteEndpoints.cs` | Defines quote API endpoints and authorization flow. |
| `QuoteRepositories.cs` | Handles quote persistence and update operations. |
| `Credential.md` | Documents development credentials and related setup information. |
| `QuotesApi.http` | Contains HTTP requests for testing the API. |

For exact class and file locations, refer to the project source code.

---

## 13. Testing Piece2 – Environment Setup

The API requires one environment variable to start. Entra ID configuration is optional and needed only when testing Entra authentication.

For complete project documentation, see this README.

Run all commands in PowerShell from the `Day3\Piece2` folder.

### 13.1 Environment Variables

| Variable | Purpose | Required? |
|---|---|---|
| `Jwt__SecretKey` | Signs and validates Internal JWTs | Yes |
| `AzureAd__TenantId` | Identifies your Entra tenant | Only for Entra |
| `AzureAd__ClientId` | Quotes API app registration client ID | Only for Entra |
| `AzureAd__Audience` | Application ID URI for Entra v1 tokens | Recommended for Entra |

Generate your own 32-byte Base64 secret. Never commit or share it.

Settings are bound to typed options (`Configuration/JwtOptions.cs` for the `Jwt` section). Later sources override earlier ones: `appsettings.json` → `appsettings.{Environment}.json` → user secrets (Development only) → environment variables.

Instead of setting `$env:Jwt__SecretKey` in every PowerShell window, you can store it once with .NET User Secrets (Development only; kept outside the repository):

```powershell
dotnet user-secrets set "Jwt:SecretKey" "<your-base64-32-byte-key>"
```

In Azure, set the App Service app setting `Jwt__SecretKey` to a Key Vault reference, for example `@Microsoft.KeyVault(SecretUri=https://<vault-name>.vault.azure.net/secrets/Jwt--SecretKey/)`. The app reads it as an ordinary environment variable.

If Entra variables are not configured, the API supports Internal JWT authentication only.

The Internal JWT issuer (`Piece2`), audience (`QuotesApi`), token lifetime (15 minutes), and database (`quotes.db`) already have defaults in `appsettings.json`.

**Important:** Environment variables set using `$env:` apply only to the current PowerShell window. Set them in the same window where you start the API.

### 13.2 Start the API (Terminal A)

Open PowerShell and navigate to the project folder:

```powershell
cd <repository-folder>\Day3\Piece2
```

Generate the required JWT secret:

```powershell
$bytes = New-Object byte[] 32
$rng = [System.Security.Cryptography.RandomNumberGenerator]::Create()
$rng.GetBytes($bytes)
$rng.Dispose()
$env:Jwt__SecretKey = [Convert]::ToBase64String($bytes)
```
<!-- # Optional: configure Entra ID when testing Entra tokens
# $env:AzureAd__TenantId = "08c95f8c-5c51-4906-8e64-58a83ccf11ac"
# $env:AzureAd__ClientId = "2411afc1-e0f1-43ea-83be-680a5ae3beaf"
# $env:AzureAd__Audience = "api:/2411afc1-e0f1-43ea-83be-680a5ae3beaf" -->


Optional: use a separate test database:

```powershell
# $env:ConnectionStrings__Quotes = "Data Source=$env:TEMP\piece1-test.db"
```

Start the API:

```powershell
dotnet run
```

Wait for the application to display:

```text
Now listening on: http://localhost:5103
```

In Development, the application creates the database and development test users automatically on first startup.

Verify the secret without displaying it:

```powershell
[Convert]::FromBase64String($env:Jwt__SecretKey).Length
```

Expected output:

```text
32
```

### 13.3 Test the API (Terminal B)

Open a second PowerShell window.

The Development test account is:

- Email: `test@piece7.local`
- Password: `Test@12345`

This account has no quote-writing permission. It can be used to test authentication and read access, but it cannot create, update, or delete quotes.

Set the base URL:

```powershell
$base = "http://localhost:5103"
```

#### Login

```powershell
$login = Invoke-RestMethod `
    -Method Post `
    -Uri "$base/api/auth/login" `
    -ContentType "application/json" `
    -Body (@{
        email = "test@piece7.local"
        password = "Test@12345"
    } | ConvertTo-Json)
```

#### Test a public GET request

```powershell
Invoke-RestMethod `
    -Method Get `
    -Uri "$base/api/quotes"
```

Expected result: the API returns the quotes without requiring an access token.

#### Test POST without a token

```powershell
try {
    Invoke-RestMethod `
        -Method Post `
        -Uri "$base/api/quotes" `
        -ContentType "application/json" `
        -Body '{"author":"Ada","text":"Hello"}'
}
catch {
    [int]$_.Exception.Response.StatusCode
}
```

Expected result:

```text
401
```

#### Test POST with the Reader token

```powershell
try {
    Invoke-RestMethod `
        -Method Post `
        -Uri "$base/api/quotes" `
        -Headers @{ Authorization = "Bearer $($login.access_token)" } `
        -ContentType "application/json" `
        -Body (@{
            author = "Ada Lovelace"
            text = "Hello"
        } | ConvertTo-Json)
}
catch {
    [int]$_.Exception.Response.StatusCode
}
```

Expected result:

```text
403
```

The token is valid, but the user does not have `quotes.write`.

#### Test quote creation with a Creator or Admin

To test successful quote creation, log in using the Creator or Admin development account documented in `Credential.md`.

Use the returned access token:

```powershell
$writeLogin = Invoke-RestMethod `
    -Method Post `
    -Uri "$base/api/auth/login" `
    -ContentType "application/json" `
    -Body (@{
        email = "<creator-or-admin-email>"
        password = "<development-password>"
    } | ConvertTo-Json)

Invoke-RestMethod `
    -Method Post `
    -Uri "$base/api/quotes" `
    -Headers @{ Authorization = "Bearer $($writeLogin.access_token)" } `
    -ContentType "application/json" `
    -Body (@{
        author = "Ada Lovelace"
        text = "Hello"
    } | ConvertTo-Json)
```

Expected result: `201 Created`.

For Entra authentication and additional manual scenarios, see the Entra authentication section and `QuotesApi.http`.

### 13.4 Run Automated Tests

Stop the API first using `Ctrl+C` in Terminal A.

Run the domain tests:

```powershell
dotnet test Tests.Domain/Tests.Domain.csproj
```

Run the integration tests:

```powershell
dotnet test Tests.Integration/Tests.Integration.csproj
```

Run the clock endpoint test:

```powershell
dotnet run --project Tests/ClockEndpointTests.csproj
```

### Previously Verified Results

| Verification | Result |
|---|---|
| Build | Passed – 0 warnings and 0 errors |
| Domain tests | 42 passed |
| Integration tests | 49 passed |
| Clock endpoint test runner | PASS |
| EF Core pending model check | Clean |
| Live HTTP walkthrough | 16 requests replayed with expected statuses |

These are the latest reported verification results. If you change the implementation, run the tests again before relying on these results.

### 13.5 Troubleshooting

| Error | Solution |
|---|---|
| `JWT SECRET KEY IS MISSING!` | Set `Jwt__SecretKey` in the PowerShell window running the API. |
| Invalid Base64 or key length error | Generate a new key using Section 13.2. |
| `Method ... named 'Fill'` | Use the PowerShell-compatible key generation command above. |
| `401` during login | Check credentials and ensure the application runs in Development. |
| `401` with an expired token | Log in again. Internal access tokens expire after 15 minutes. |
| `403` during POST | Check that the logged-in user has `quotes.write`. |
| `403` during PUT or DELETE | Check the user's permissions and whether they own the quote. |
| Build output is locked | Stop the running API using `Ctrl+C` before building or testing. |
| Port 5103 is already in use | Stop the other Piece2 process or configure a different port. |

**Security:** Never commit JWT secrets, access tokens, refresh tokens, passwords, or other credentials to Git.

---

## 14. Testing Scope and Limitations

The implementation was verified with:

- 42 domain tests.
- 49 integration tests.
- Clock endpoint test.
- Successful build with zero warnings and errors.
- Clean Entity Framework pending model check.
- A live HTTP walkthrough of 16 requests with expected statuses.

The tests cover permission checks, quote ownership, admin access, missing quotes, and invalid tokens.

### Entra Testing Limitation

The Entra authorization tests use constructed claims.

Real access tokens from a live Azure Entra app registration have not yet been tested end to end.

Therefore, live token validation, real tenant configuration, and actual application-role assignment should be verified separately before production deployment.

---

## 15. Important Security Decisions

1. **Ownership comes from the token:** The client cannot assign or change `CreatedBy`.
2. **Permission and ownership are separate:** Having `quotes.write` does not automatically allow a Creator to modify another user's quote.
3. **Admin requires both permissions:** An Admin needs `quotes.write` to enter a write endpoint and `quotes.admin` to bypass ownership.
4. **Different identity providers use different claims:** Internal JWT permissions come from `scope`; Entra permissions come from `roles`.
5. **Issuer-separated ownership:** Internal and Entra users have different ownership key prefixes.
6. **Existing quotes remain supported:** A null `CreatedBy` value is allowed, but only an Admin can modify or delete that quote.
7. **GET endpoints remain public:** Read operations do not require the new write permissions.
8. **Permissions in existing tokens can become stale:** An already-issued access token retains its permission claims until it expires. New permissions are reflected when a new token is generated.
9. **Invalid tokens are rejected:** The API validates the selected authentication scheme rather than trusting unvalidated identity claims.

---

## 16. Implementation Summary

In this implementation, we added permission-based and resource-based authorization to the Quotes API.

Internal users receive permissions from the database, which are included in their JWT tokens. Entra users receive permissions through application roles. The API identifies the caller, checks the required permissions, and verifies quote ownership before allowing update or delete operations.

The result is a Quotes API that supports both internal and Entra authentication while enforcing Reader, Creator, and Admin access rules.

**The key design principle is that authentication identifies the caller, permissions determine what operations they can perform, and ownership determines which quote they can modify.**