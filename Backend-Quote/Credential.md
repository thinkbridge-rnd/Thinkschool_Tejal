# Piece2 – Quotes API

## Project Setup

### 1. Clone the repository

```bash
git clone YOUR_REPOSITORY_URL
cd Piece2
```

### 2. Configure JWT Secret

The application requires a 256-bit JWT signing key stored in an environment variable.

Generate your own secret using Windows PowerShell:

```powershell
$bytes = New-Object byte[] 32
[System.Security.Cryptography.RandomNumberGenerator]::Fill($bytes)
$secret = [Convert]::ToBase64String($bytes)

[Environment]::SetEnvironmentVariable(
    "Jwt__SecretKey",
    $secret,
    "User"
)

$env:Jwt__SecretKey = $secret
```

For Linux/macOS:

```bash
export Jwt__SecretKey="$(openssl rand -base64 32)"
```

**Important:**
- Generate your own secret key.
- Never commit the secret to GitHub.
- Do not store the actual secret in `appsettings.json`.
- If you open a new PowerShell terminal, restart it or load the saved variable into that terminal.

### 3. Restore dependencies

```bash
dotnet restore
```

### 4. Apply database migrations

```bash
dotnet ef database update
```

### 5. Run the application

```bash
dotnet run --project Piece2.csproj
```

The application also applies pending database migrations automatically during startup.

## Development Test Credentials

> **Development only.** These accounts are created only when the application runs in the
> `Development` environment. They are never seeded in any other environment.
> Do not use them, or this password, in production.

On every Development startup, `Data/DevelopmentUserSeeder.cs` creates any missing account
and corrects each account's permissions to match this table (missing permissions are added,
extra ones removed). All accounts share the same development password: `Test@12345`.

| Email | Permissions | Access |
|---|---|---|
| `reader@piece2.local` | *(none)* | Read only |
| `creator@piece2.local` | `quotes.write` | Create quotes; update/delete **own** quotes |
| `admin@piece2.local` | `quotes.write`, `quotes.admin` | Create quotes; update/delete **any** quote |
| `test@piece7.local` | *(none)* | Read only (original development account) |

Viewing quotes (`GET`) needs no account at all.

## Authentication

The API supports:

- User login with email and password.
- JWT access tokens with a 15-minute expiry.
- Refresh tokens with a 7-day expiry.
- Refresh token rotation on every successful refresh.
- Refresh token reuse detection and token-family revocation.
- Logout by revoking the refresh token.

## Authorization

Two token types are accepted (the `Smart` scheme picks one by the token's `iss`):

| Caller | Permissions come from | Identity stored as `CreatedBy` |
|---|---|---|
| Internal JWT (`iss` = `Jwt:Issuer`) | `scope` claim, filled from the `UserPermissions` table at login/refresh | `internal:{sub}` |
| Microsoft Entra JWT | `roles` claim (Entra App Roles `quotes.write`, `quotes.admin`) | `entra:{oid}` |

A claim is only trusted when it comes from the issuer it belongs to. Entra's `access_as_user`
scope only proves the token is meant for this API; it is **not** a quote permission.

| Endpoint | Rule |
|---|---|
| `GET /api/quotes`, `GET /api/quotes/{id}` | Public; everyone sees all quotes |
| `POST /api/quotes` | `quotes.write`; the creator is taken from the token, never the body |
| `PUT /api/quotes/{id}` | `quotes.write`, **and** own quote or `quotes.admin` |
| `DELETE /api/quotes/{id}` | `quotes.write`, **and** own quote or `quotes.admin` |

Expected status codes for writes: `401` no/invalid token · `403` missing permission or not the
owner · `404` quote missing or deleted · `400` invalid body · `201`/`200`/`204` success.

Quotes created before creator tracking (`CreatedBy` is empty) can only be changed by admins.
Permission changes take effect on the next login or refresh (access tokens last 15 minutes).

Examples: `QuotesApi.http`.

## Security Notes

- Passwords are hashed using BCrypt.
- Refresh tokens are stored as SHA-256 hashes in the database.
- JWT signing keys are loaded from environment variables.
- Reuse of a rotated refresh token triggers a security event and revokes the associated token family.
- Access tokens remain valid until expiry; logout revokes the refresh token.