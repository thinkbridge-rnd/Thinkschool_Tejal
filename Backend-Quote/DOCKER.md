# Running Piece2 in Docker

How to build the Piece2 Quotes API image and run it as a container.

The API needs a JWT secret key to start. The image does not contain one: you supply it when you start the container.

## 1. Prerequisites

- Docker Desktop installed and running (`docker info` shows the server).
- The .NET 11 SDK, to build the image.
- The image `quotes-api:0.1.0`, built from Piece2.

To build the image, run this from the `Day3\Piece2` folder:

```powershell
dotnet publish Piece2.csproj -c Release -t:PublishContainer
```

The image name, tag and base image (`mcr.microsoft.com/dotnet/aspnet:11.0`) are set in `Piece2.csproj`, so this command needs no Dockerfile.

## 2. Generate a secure JWT secret

PowerShell 7 or later:

```powershell
$bytes = New-Object byte[] 32
[System.Security.Cryptography.RandomNumberGenerator]::Fill($bytes)
$jwtSecret = [Convert]::ToBase64String($bytes)
```

Windows PowerShell 5.1 (the version built into Windows) does not have `Fill`. Use this instead:

```powershell
$bytes = New-Object byte[] 32
$rng = [System.Security.Cryptography.RandomNumberGenerator]::Create()
$rng.GetBytes($bytes)
$rng.Dispose()
$jwtSecret = [Convert]::ToBase64String($bytes)
```

Both versions fill 32 bytes from the operating system's cryptographically secure random number generator, then convert them to a 44-character Base64 string. The API requires exactly 32 bytes (256 bits) for HMAC-SHA256 signing.

`$jwtSecret` exists only in the current PowerShell window. Run the next step in the same window.

## 3. Run the container

```powershell
docker run --rm -p 8080:8080 -e "Jwt__SecretKey=$jwtSecret" quotes-api:0.1.0
```

- `-e "Jwt__SecretKey=$jwtSecret"` passes the secret when the container starts. It is not stored in the image.
- `-p 8080:8080` makes the API available at `http://localhost:8080`.
- `--rm` removes the container when it stops.

The API is ready when the output shows:

```
Now listening on: http://[::]:8080
Application started. Press Ctrl+C to shut down.
```

Without a secret, the API stops at startup with `ERROR: JWT SECRET KEY IS MISSING!`.

### Where the data is stored

Inside the container, SQLite uses `/tmp/quotes.db`. The image sets this path; it is not a secret. The API creates the database and applies its migrations at startup.

Data in `/tmp` is temporary: it is lost when the container is removed, which `--rm` does as soon as the container stops. To keep the data between runs, add a named volume:

```powershell
docker run --rm -p 8080:8080 -e "Jwt__SecretKey=$jwtSecret" -v quotes-data:/tmp quotes-api:0.1.0
```

## 4. Verify the application

In a second PowerShell window:

```powershell
Invoke-RestMethod http://localhost:8080/health
```

The API returns this JSON:

```json
{
  "status": "Healthy"
}
```

`Invoke-RestMethod` shows it as a table:

```
status
------
Healthy
```

To see the HTTP status code and raw response, use curl:

```powershell
curl.exe -i http://localhost:8080/health
```

Expected result: `HTTP/1.1 200 OK`, with the body `{"status":"Healthy"}`.

Use `curl.exe`, not `curl`: in Windows PowerShell 5.1, `curl` is an alias for `Invoke-WebRequest`.

`/health` is public: it needs no JWT. It is served by the Piece2 application itself, so a `200 OK` confirms that the real API is running.

Two separate things are involved:

- **Startup checks run once, before the API accepts requests.** The API validates its JWT settings, then creates the SQLite database and applies its migrations. If either step fails, the API stops and `/health` never answers.
- **`/health` is a liveness check only.** It reports that the process is running and can serve requests. It does not query the database, so it would still return `Healthy` if the database became unavailable after startup.

## 5. Stop the container

Press **Ctrl+C** in the window running `docker run`. The output shows `Application is shutting down...`, and `--rm` removes the container.

If the container keeps running, stop it from another window:

```powershell
docker ps
docker stop <container-id>
```

## 6. Security notes

- Never commit the generated JWT secret, and never write it into documentation, source code or a Dockerfile.
- Never build secrets into container images. Anyone with the image could read them.
- Generate a separate key for each environment, such as your own machine and Azure.
- Changing the JWT secret invalidates every token signed with the previous key, so users must sign in again.
- Do not disable or bypass the JWT startup check to make the container start without a secret. Supply the secret instead.
