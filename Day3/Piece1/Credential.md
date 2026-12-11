# Piece1 – Quotes API

## Project Setup

### 1. Clone the repository

```bash
git clone YOUR_REPOSITORY_URL
cd Piece1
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
dotnet run --project Piece1.csproj
```

The application also applies pending database migrations automatically during startup.

## Development Test Credentials

When the application runs in the Development environment, a test user is automatically created if it does not already exist.

| Field | Value |
|---|---|
| Email | `test@piece7.local` |
| Password | `Test@12345` |

**Note:** These credentials are intended for local development and testing only. Do not use them in production.

## Authentication

The API supports:

- User login with email and password.
- JWT access tokens with a 15-minute expiry.
- Refresh tokens with a 7-day expiry.
- Refresh token rotation on every successful refresh.
- Refresh token reuse detection and token-family revocation.
- Logout by revoking the refresh token.

## Security Notes

- Passwords are hashed using BCrypt.
- Refresh tokens are stored as SHA-256 hashes in the database.
- JWT signing keys are loaded from environment variables.
- Reuse of a rotated refresh token triggers a security event and revokes the associated token family.
- Access tokens remain valid until expiry; logout revokes the refresh token.