
# Testing Piece2 – Environment Setup

The API requires one environment variable to start. Entra ID configuration is optional and needed only when testing Entra authentication.

For complete project documentation, see [README.md](README.md).

Run all commands in PowerShell from the `Day3\Piece2` folder.

## 1. Environment Variables

| Variable | Purpose | Required? |
|---|---|---|
| `Jwt__SecretKey` | Signs and validates Internal JWTs | Yes |
| `AzureAd__TenantId` | Identifies your Entra tenant | Only for Entra |
| `AzureAd__ClientId` | Quotes API app registration client ID | Only for Entra |
| `AzureAd__Audience` | Application ID URI for Entra v1 tokens | Recommended for Entra |

Generate your own 32-byte Base64 secret. Never commit or share it.

If Entra variables are not configured, the API supports Internal JWT authentication only.

The Internal JWT issuer (`Piece2`), audience (`QuotesApi`), token lifetime (15 minutes), and database (`quotes.db`) already have defaults in `appsettings.json`.

**Important:** Environment variables set using `$env:` apply only to the current PowerShell window. Set them in the same window where you start the API.

## 2. Start the API (Terminal A)

```powershell
cd <repository-folder>\Day3\Piece2

# Generate the required JWT secret
$bytes = New-Object byte[] 32
$rng = [System.Security.Cryptography.RandomNumberGenerator]::Create()
$rng.GetBytes($bytes)
$rng.Dispose()
$env:Jwt__SecretKey = [Convert]::ToBase64String($bytes)

# Optional: configure Entra ID when testing Entra tokens
# $env:AzureAd__TenantId = "08c95f8c-5c51-4906-8e64-58a83ccf11ac"
# $env:AzureAd__ClientId = "2411afc1-e0f1-43ea-83be-680a5ae3beaf"
# $env:AzureAd__Audience = "api://2411afc1-e0f1-43ea-83be-680a5ae3beaf"

# Optional: use a separate test database
# $env:ConnectionStrings__Quotes = "Data Source=$env:TEMP\piece1-test.db"

dotnet run
```

Wait for:

```text
Now listening on: http://localhost:5103
```

In Development, the application creates the database and test user automatically on first startup.

Verify the secret without displaying it:

```powershell
[Convert]::FromBase64String($env:Jwt__SecretKey).Length
```

Expected output: `32`.

## 3. Test the API (Terminal B)

The Development test account is:

- Email: `test@piece7.local`
- Password: `Test@12345`

### Login and create a quote

```powershell
$base = "http://localhost:5103"

$login = Invoke-RestMethod `
    -Method Post `
    -Uri "$base/api/auth/login" `
    -ContentType "application/json" `
    -Body (@{
        email = "test@piece7.local"
        password = "Test@12345"
    } | ConvertTo-Json)

# Create a quote using the access token
Invoke-RestMethod `
    -Method Post `
    -Uri "$base/api/quotes" `
    -Headers @{ Authorization = "Bearer $($login.access_token)" } `
    -ContentType "application/json" `
    -Body (@{
        author = "Ada Lovelace"
        text = "Hello"
    } | ConvertTo-Json)
```

Expected result: `201 Created`.

### Test without a token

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

Expected result: `401 Unauthorized`.

For Entra authentication and additional manual scenarios, see Section 8 of the main README.

## 4. Run Automated Tests

Stop the API first using `Ctrl+C` in Terminal A.

```powershell
dotnet test Tests.Domain/Tests.Domain.csproj

dotnet test Tests.Integration/Tests.Integration.csproj

dotnet run --project Tests/ClockEndpointTests.csproj
```

Previously verified results:

- Domain tests: 18 passed.
- Integration tests: 1 passed.
- Clock endpoint test runner: PASS.

## 5. Troubleshooting

| Error | Solution |
|---|---|
| `JWT SECRET KEY IS MISSING!` | Set `Jwt__SecretKey` in the PowerShell window running the API. |
| Invalid Base64 or key length error | Generate a new key using Section 2. |
| `Method ... named 'Fill'` | Use the PowerShell-compatible key generation command above. |
| `401` during login | Check credentials and ensure the application runs in Development. |
| `401` with an expired token | Log in again. Internal tokens expire after 15 minutes. |
| Build output is locked | Stop the running API using `Ctrl+C` before building or testing. |
| Port 5103 is already in use | Stop the other Piece2 process or configure a different port. |

**Security:** Never commit JWT secrets, access tokens, refresh tokens, or other credentials to Git.
