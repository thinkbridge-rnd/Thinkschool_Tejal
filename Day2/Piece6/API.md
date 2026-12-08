# Quotes API – Endpoint Documentation

## Base URL

```text
http://localhost:5103
```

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
  "password": "your-password"
}
```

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
