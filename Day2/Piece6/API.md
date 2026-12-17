# Quotes API – Endpoint Documentation

## Base URL

```text
http://localhost:5103
```

## Setup: JWT Secret Key

The API signs and validates JWTs with a secret key read from the configuration value `Jwt:SecretKey`.
The key is **not** stored in `appsettings.json` and must never be committed to source control.
Set it as an environment variable named `Jwt__SecretKey` (the double underscore maps to `:`).

If the key is missing, the API fails at startup with `JWT secret key is missing.`
The key must be a **base64-encoded, 32-byte (256-bit)** value; any other length fails at startup.

### Windows (PowerShell)

Generate a cryptographically random key and save it as a user-level environment variable:

```powershell
$bytes = New-Object byte[] 32
[System.Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($bytes)
$key = [Convert]::ToBase64String($bytes)
[Environment]::SetEnvironmentVariable("Jwt__SecretKey", $key, "User")
```

Close and reopen your terminal (and VS Code, if you run the API from it) so the new variable is picked up.

To set it only for the current terminal session instead:

```powershell
$env:Jwt__SecretKey = $key
```

### macOS / Linux (bash)

```bash
export Jwt__SecretKey="$(openssl rand -base64 32)"
```

Add the line to `~/.bashrc` or `~/.zshrc` to keep it across sessions.

### Verify and run

```powershell
# PowerShell: prints True if the variable is set
[bool]$env:Jwt__SecretKey

dotnet run
```

> Changing the key invalidates all previously issued access tokens; users must log in again.

## Authentication

The API uses JWT Bearer authentication.

To access protected endpoints:

1. Call `POST /api/auth/login` with valid credentials.
2. Copy the returned `access_token`.
3. Include it in the Authorization header:

```http
Authorization: Bearer <access_token>
```

## API Endpoints

### 1. Authentication

| Method | Endpoint | Description | Authentication |
|---|---|---|---|
| POST | `/api/auth/login` | Authenticate a user and receive access and refresh tokens | Public |

**Login request:**

```json
{
  "email": "test@example.com",
  "password": "Test@12345"
}
```

> This test account is created automatically at startup, only when the API runs in the Development environment (the default for `dotnet run` in this project). It is never created in Production or any other environment, and is for local testing only.

**Successful response:** `200 OK`

```json
{
  "access_token": "<jwt-token>",
  "refresh_token": "<refresh-token>",
  "expires_in": 900
}
```

### 2. Quotes

| Method | Endpoint | Description | Authentication |
|---|---|---|---|
| GET | `/api/quotes` | Retrieve quotes | Not required |
| GET | `/api/quotes/{id}` | Retrieve a quote by ID | Not required |
| POST | `/api/quotes` | Create a quote | Required |
| DELETE | `/api/quotes/{id}` | Soft-delete a quote | Required |

### 3. Authorization Rules

Protected endpoints require a valid, unexpired JWT access token.

| Scenario | Expected response |
|---|---|
| No access token on protected endpoint | 401 Unauthorized |
| Invalid access token | 401 Unauthorized |
| Expired access token | 401 Unauthorized |
| Valid access token | Request proceeds |
| Request to public GET endpoint without token | Request proceeds |

### 4. Important Notes

- Passwords are stored as BCrypt hashes, never as plain text.
- Access tokens expire after 15 minutes.
- Refresh-token lifecycle endpoints will be documented after their implementation.
- Public GET endpoints do not require JWT authentication.
- Protected endpoints use JWT Bearer authentication.
