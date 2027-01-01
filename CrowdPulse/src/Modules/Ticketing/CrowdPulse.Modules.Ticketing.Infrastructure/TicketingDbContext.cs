using CrowdPulse.Modules.Ticketing.Domain;
using Microsoft.EntityFrameworkCore;

namespace CrowdPulse.Modules.Ticketing.Infrastructure;

public sealed class TicketingDbContext(DbContextOptions<TicketingDbContext> options) : DbContext(options)
{
    public DbSet<TicketType> TicketTypes => Set<TicketType>();
    public DbSet<TicketHold> Holds => Set<TicketHold>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<TicketType>(type =>
        {
            // Last line of defence: the database itself refuses to oversell.
            type.ToTable("ticketing_TicketTypes", t => t.HasCheckConstraint(
                "CK_ticketing_TicketTypes_Reserved", "\"Reserved\" >= 0 AND \"Reserved\" <= \"Capacity\""));
            type.Property(t => t.Id).ValueGeneratedNever();
            type.HasIndex(t => t.EventId);
        });

        modelBuilder.Entity<TicketHold>(hold =>
        {
            hold.ToTable("ticketing_Holds");
            hold.HasKey(h => h.BookingId);
            hold.Property(h => h.BookingId).ValueGeneratedNever();
            hold.OwnsMany(h => h.Lines, line =>
            {
                line.ToTable("ticketing_HoldLines");
                line.WithOwner().HasForeignKey("BookingId");
                line.HasKey("BookingId", nameof(TicketHoldLine.TicketTypeId));
            });
        });
    }
}
