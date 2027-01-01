namespace CrowdPulse.Modules.Bookings.Domain;

/// <summary>The customer's details as they were when the booking was placed.</summary>
public sealed record Customer(Guid CustomerId, string Email);
