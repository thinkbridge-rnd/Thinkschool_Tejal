
using Microsoft.EntityFrameworkCore;
using Piece2.Data;
using Piece2.Models;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Piece2.Authorization;
using Piece2.Configuration;
using Microsoft.IdentityModel.Tokens;
using Piece2.Endpoints;
using Piece2.Extensions;
using Piece2.Middleware;
using Serilog;
using Serilog.Context;

var builder = WebApplication.CreateBuilder(args);
builder.Configuration.AddKeyVaultIfConfigured();

builder.Logging.ClearProviders();

builder.Host.UseSerilog((context, configuration) =>
{
    configuration
        .ReadFrom.Configuration(context.Configuration)
        .Enrich.FromLogContext();
},
// Also pass events to ILoggerProviders registered in DI, e.g. the OpenTelemetry
// provider that UseAzureMonitor adds. ClearProviders above leaves no other provider.
writeToProviders: true);

builder.Services.AddInfrastructure(builder.Configuration);
builder.Services.AddObservability(builder.Configuration);

// Development-only named client for the diagnostics self-call (see DiagnosticsEndpoints).
if (builder.Environment.IsDevelopment())
{
    builder.Services.AddHttpClient(DiagnosticsEndpoints.HttpClientName, (sp, client) =>
    {
        var baseAddress = sp.GetRequiredService<IConfiguration>()[DiagnosticsEndpoints.BaseAddressKey];

        if (Uri.TryCreate(baseAddress, UriKind.Absolute, out var uri))
        {
            client.BaseAddress = uri;
        }
    });
}

builder.Services.AddTransient<ExceptionHandlingMiddleware>();

// JwtBearer is configured before the container is built, so bind the same JwtOptions
// directly; services receive it through IOptions<JwtOptions> (see AddInfrastructure).
var jwtOptions = builder.Configuration
    .GetSection(JwtOptions.SectionName)
    .Get<JwtOptions>() ?? new JwtOptions();

// Validate JWT secret key.
var secretKey = jwtOptions.SecretKey;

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
    Console.WriteLine("\ndotnet run --project Piece2.csproj");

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

// Microsoft Entra ID settings (from configuration / environment variables, never hardcoded).
var entraTenantId = builder.Configuration["AzureAd:TenantId"];
var entraClientId = builder.Configuration["AzureAd:ClientId"];
var entraAudience = builder.Configuration["AzureAd:Audience"]; // Application ID URI

// Entra is only routed to when it is configured; otherwise every token goes to Internal.
var entraEnabled =
    !string.IsNullOrWhiteSpace(entraTenantId) &&
    !string.IsNullOrWhiteSpace(entraClientId);

// v2.0 access tokens use the first issuer, v1.0 access tokens the second.
string[] entraIssuers = entraEnabled
    ?
    [
        $"https://login.microsoftonline.com/{entraTenantId}/v2.0",
        $"https://sts.windows.net/{entraTenantId}/"
    ]
    : [];

// v2.0 access tokens carry the Client ID as aud, v1.0 tokens the Application ID URI.
string[] entraAudiences = new[] { entraClientId, entraAudience }
    .Where(a => !string.IsNullOrWhiteSpace(a))
    .Select(a => a!)
    .ToArray();

const string EntraRequiredScope = "access_as_user";

// Configure JWT authentication.
builder.Services
    .AddAuthentication("Smart")
.AddPolicyScheme("Smart", "Select JWT scheme", options =>
{
    // Reads (without validating) the token's iss claim only to choose a scheme;
    // the selected scheme performs full signature, issuer, audience and lifetime validation.
    options.ForwardDefaultSelector = context =>
    {
        string? authorization = context.Request.Headers.Authorization;

        if (entraEnabled &&
            authorization?.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) == true)
        {
            var token = authorization["Bearer ".Length..].Trim();
            var handler = new System.IdentityModel.Tokens.Jwt.JwtSecurityTokenHandler();

            try
            {
                if (handler.CanReadToken(token) &&
                    entraIssuers.Contains(
                        handler.ReadJwtToken(token).Issuer,
                        StringComparer.OrdinalIgnoreCase))
                {
                    return "Entra";
                }
            }
            catch (Exception ex) when (
                ex is ArgumentException or System.Text.Json.JsonException or NullReferenceException)
            {
                // Shaped like a JWT (x.y.z) but not decodable: the token library throws one of these
                // three, e.g. for the header {"cty":[1]}. The Internal scheme rejects the token (401).
            }
        }

        return "Internal";
    };
})
    .AddJwtBearer("Internal", options =>
    {
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(keyBytes),

            ValidateIssuer = true,
            ValidIssuer = jwtOptions.Issuer,

            ValidateAudience = true,
            ValidAudience = jwtOptions.Audience,

            ValidateLifetime = true,
            ClockSkew = TimeSpan.Zero
        };
    })
    .AddJwtBearer("Entra", options =>
{
   
    // Signing keys are discovered from the tenant's OpenID Connect metadata.
    options.Authority =
        $"https://login.microsoftonline.com/{entraTenantId}/v2.0";

    // Keep Entra claim names as issued (scp, oid, tid) instead of mapping them.
    options.MapInboundClaims = false;

    options.TokenValidationParameters = new TokenValidationParameters
    {
        ValidateIssuer = true,
        ValidIssuers = entraIssuers,

        ValidateAudience = true,
        ValidAudiences = entraAudiences,

        ValidateLifetime = true,
        ValidateIssuerSigningKey = true,

        NameClaimType = "name"
    };

    options.Events = new JwtBearerEvents
    {
        // Two kinds of token are accepted:
        //   delegated (a user):          scp contains access_as_user
        //   app-only (Managed Identity): idtyp=app and no scp; what it may do is decided by
        //                                the policies (quotes.read only, see CallerIdentity)
        // Anything else, e.g. an ID token (no scp, no idtyp), is rejected here.
        OnTokenValidated = context =>
        {
            var scopes = context.Principal?.FindFirst("scp")?.Value
                .Split(' ', StringSplitOptions.RemoveEmptyEntries) ?? [];

            var isAppOnly =
                context.Principal is not null && CallerIdentity.IsAppOnly(context.Principal);

            if (!scopes.Contains(EntraRequiredScope) && !isAppOnly)
            {
                context.Fail(
                    $"Token is neither a delegated access token with the '{EntraRequiredScope}' " +
                    "scope nor an app-only access token.");
            }

            return Task.CompletedTask;
        }
    };
});

 builder.Services.AddEntraBackchannel("Entra");
 
builder.Services.AddAuthorization(options =>
{
    options.AddPolicy("EntraOnly", policy =>
    {
        policy.AddAuthenticationSchemes("Entra");
        policy.RequireAuthenticatedUser();
        // Entra users only, as before app-only tokens were accepted.
        policy.RequireAssertion(context => !CallerIdentity.IsAppOnly(context.User));
    });

    // Permission policies: no scheme listed, so they use the default Smart scheme
    // and work for both Internal and Entra tokens.
    options.AddPolicy(Policies.QuotesWrite, policy =>
    {
        policy.RequireAuthenticatedUser();
        policy.AddRequirements(new PermissionRequirement(Permissions.QuotesWrite));
    });

    options.AddPolicy(Policies.QuotesAdmin, policy =>
    {
        policy.RequireAuthenticatedUser();
        policy.AddRequirements(new PermissionRequirement(Permissions.QuotesAdmin));
    });

    options.AddPolicy(Policies.QuotesProtectedRead, policy =>
    {
        policy.RequireAuthenticatedUser();
        policy.AddRequirements(new ProtectedReadRequirement());
    });

    // Resource-based: evaluated with IAuthorizationService.AuthorizeAsync(user, quote, ...).
    options.AddPolicy(Policies.QuoteOwnerOrAdmin, policy =>
    {
        policy.RequireAuthenticatedUser();
        policy.AddRequirements(new QuoteOwnerOrAdminRequirement());
    });
});

// Knows which issuer each trusted claim must come from (Internal: Jwt:Issuer, Entra: entraIssuers).
builder.Services.AddSingleton(new CallerIdentity(
    string.IsNullOrWhiteSpace(jwtOptions.Issuer)
        ? throw new InvalidOperationException("JWT issuer is missing.")
        : jwtOptions.Issuer,
    entraIssuers));

builder.Services.AddSingleton<IAuthorizationHandler, PermissionHandler>();
builder.Services.AddSingleton<IAuthorizationHandler, ProtectedReadHandler>();
builder.Services.AddSingleton<IAuthorizationHandler, QuoteOwnerOrAdminHandler>();

// Basic liveness check: reports Healthy while the process can serve requests.
builder.Services.AddHealthChecks();

var app = builder.Build();

app.Use(async (ctx, next) =>
{
    using (LogContext.PushProperty("TraceId", ctx.TraceIdentifier))
    {
        await next();
    }
});

app.UseMiddleware<ExceptionHandlingMiddleware>();

app.UseAuthentication();
app.UseAuthorization();

app.MapAuthEndpoints();
app.MapQuoteEndpoints();
app.MapCollectionEndpoints();

// Public so Docker and monitoring tools can probe it without a JWT.
app.MapHealthChecks("/health", new HealthCheckOptions
{
    ResponseWriter = (context, report) =>
        context.Response.WriteAsJsonAsync(new { status = report.Status.ToString() })
}).AllowAnonymous();

if (app.Environment.IsDevelopment())
{
    app.MapDiagnosticsEndpoints();
}

await app.ApplyMigrationsAsync(app.Lifetime.ApplicationStopping);

// Create development users and their permissions only in the Development environment on SQLite.
// A SQL Server database can be shared or in Azure, so it never gets the repository password.
bool allowDevelopmentPassword;

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider
        .GetRequiredService<QuotesDbContext>();

    allowDevelopmentPassword = app.Environment.IsDevelopment() && db.Database.IsSqlite();

    if (allowDevelopmentPassword)
        await DevelopmentUserSeeder.SeedAsync(db);
}

// Create the configured admin user in any environment (including Production)
// when SeedUser:Enabled is true. Does nothing otherwise.
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<QuotesDbContext>();
    var logger = scope.ServiceProvider
        .GetRequiredService<ILoggerFactory>()
        .CreateLogger(typeof(ConfiguredUserSeeder).FullName!);

    await ConfiguredUserSeeder.SeedAsync(
        db, app.Configuration, logger, app.Lifetime.ApplicationStopping,
        rejectDevelopmentPassword: !allowDevelopmentPassword);

    // Everywhere else the reader/creator/test accounts exist only when
    // DevelopmentUsers:Enabled is true and DevelopmentUsers:Password is set.
    if (!allowDevelopmentPassword)
    {
        await DevelopmentUserSeeder.SeedConfiguredAsync(
            db, app.Configuration, logger, app.Lifetime.ApplicationStopping);
    }
}

app.Run();

public partial class Program;
