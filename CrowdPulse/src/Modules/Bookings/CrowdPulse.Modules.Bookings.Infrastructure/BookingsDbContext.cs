using CrowdPulse.Modules.Bookings.Domain;
using Microsoft.EntityFrameworkCore;

namespace CrowdPulse.Modules.Bookings.Infrastructure;

public sealed class BookingsDbContext(DbContextOptions<BookingsDbContext> options) : DbContext(options)
{
    public DbSet<Booking> Bookings => Set<Booking>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Booking>(booking =>
        {
            // SQLite has no schemas, so a table prefix marks which module owns a table.
            booking.ToTable("bookings_Bookings");
            booking.Property(b => b.Id).ValueGeneratedNever();
            booking.Property(b => b.Status).HasConversion<string>();
            booking.Property(b => b.Version).IsConcurrencyToken();
            booking.ComplexProperty(b => b.Customer);
            booking.Ignore(b => b.DomainEvents);

            // Stored as UTC ticks because SQLite cannot compare DateTimeOffset values.
            booking.Property(b => b.ExpiresAt)
                .HasConversion(v => v.UtcTicks, v => new DateTimeOffset(v, TimeSpan.Zero));
            booking.HasIndex(b => new { b.Status, b.ExpiresAt });
            booking.HasIndex(b => b.EventId);

            booking.OwnsMany(b => b.Lines, line =>
            {
                line.ToTable("bookings_BookingLines");
                line.WithOwner().HasForeignKey("BookingId");
                line.HasKey("BookingId", nameof(BookingLine.TicketTypeId));
                line.OwnsOne(l => l.UnitPrice);
                line.Navigation(l => l.UnitPrice).IsRequired();
            });
        });
    }
}
