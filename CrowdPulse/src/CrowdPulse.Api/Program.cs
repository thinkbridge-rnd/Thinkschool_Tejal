using CrowdPulse.Modules.Bookings.Infrastructure;
using CrowdPulse.Modules.Notifications;
using CrowdPulse.Modules.Ticketing.Infrastructure;

var builder = WebApplication.CreateBuilder(args);

var connectionString = builder.Configuration.GetConnectionString("CrowdPulse")
    ?? throw new InvalidOperationException("Connection string 'CrowdPulse' is missing.");

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddHealthChecks();

// Composition root: the only place that sees every module's implementation.
// Events, Payments and CheckIn have no services to register yet.
builder.Services.AddTicketingModule(connectionString);
builder.Services.AddBookingsModule(connectionString);
builder.Services.AddNotificationsModule();

var app = builder.Build();

app.MapHealthChecks("/health");

app.Run();

public partial class Program;
