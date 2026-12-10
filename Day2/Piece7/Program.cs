
using Microsoft.EntityFrameworkCore;
using Piece7.Data;
using Piece7.Models;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;
using Piece7.Endpoints;
using Piece7.Extensions;
using Piece7.Middleware;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddInfrastructure(builder.Configuration);

builder.Services.AddTransient<ExceptionHandlingMiddleware>();

// Validate JWT secret key.
var secretKey = builder.Configuration["Jwt:SecretKey"];

if (string.IsNullOrWhiteSpace(secretKey))
{
    Console.ForegroundColor = ConsoleColor.Red;
    Console.WriteLine("\n========================================");
    Console.WriteLine(" ERROR: JWT SECRET KEY IS MISSING!");
    Console.WriteLine("========================================");

    Console.ForegroundColor = ConsoleColor.Yellow;
    Console.WriteLine("\nTo fix this, open PowerShell and run:");

    Console.ForegroundColor = ConsoleColor.Green;
    Console.WriteLine(
        "\n$bytes = New-Object byte[] 32; " +
        "$rng = [System.Security.Cryptography.RandomNumberGenerator]::Create(); " +
        "$rng.GetBytes($bytes); " +
        "$env:Jwt__SecretKey = [Convert]::ToBase64String($bytes); " +
        "$rng.Dispose()");

    Console.ForegroundColor = ConsoleColor.Yellow;
    Console.WriteLine("\nThen start the application again:");

    Console.ForegroundColor = ConsoleColor.Green;
    Console.WriteLine("\ndotnet run --project Piece7.csproj");

    Console.ResetColor();

    return;
}

byte[] keyBytes;

try
{
    keyBytes = Convert.FromBase64String(secretKey);
}
catch (FormatException)
{
    Console.ForegroundColor = ConsoleColor.Red;
    Console.WriteLine("\nERROR: JWT secret key is not valid Base64.");
    Console.WriteLine("Please generate a new key using the command in README.md.");
    Console.ResetColor();

    return;
}

if (keyBytes.Length != 32)
{
    Console.ForegroundColor = ConsoleColor.Red;
    Console.WriteLine("\nERROR: JWT secret key must be exactly 32 bytes (256 bits).");
    Console.WriteLine("Please generate a new key using the command in README.md.");
    Console.ResetColor();

    return;
}

// Configure JWT authentication.
builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(keyBytes),

            ValidateIssuer = true,
            ValidIssuer = builder.Configuration["Jwt:Issuer"],

            ValidateAudience = true,
            ValidAudience = builder.Configuration["Jwt:Audience"],

            ValidateLifetime = true,
            ClockSkew = TimeSpan.Zero
        };
    });

builder.Services.AddAuthorization();

var app = builder.Build();

app.UseMiddleware<ExceptionHandlingMiddleware>();

app.UseAuthentication();
app.UseAuthorization();

app.MapAuthEndpoints();
app.MapQuoteEndpoints();
app.MapCollectionEndpoints();

await app.ApplyMigrationsAsync(app.Lifetime.ApplicationStopping);

// Create test user only in Development environment.
if (app.Environment.IsDevelopment())
{
    using (var scope = app.Services.CreateScope())
    {
        var db = scope.ServiceProvider
            .GetRequiredService<QuotesDbContext>();

        const string email = "test@piece7.local";
        const string password = "Test@12345";

        var userExists = await db.Users
            .AnyAsync(u => u.Email == email);

        if (!userExists)
        {
            var passwordHash =
                BCrypt.Net.BCrypt.HashPassword(password);

            db.Users.Add(new User(email, passwordHash));

            await db.SaveChangesAsync();
        }
    }
}

app.Run();

public partial class Program;
