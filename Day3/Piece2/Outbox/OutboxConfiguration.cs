using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Piece2.Outbox;

public sealed class OutboxConfiguration : IEntityTypeConfiguration<OutboxMessage>
{
    public void Configure(EntityTypeBuilder<OutboxMessage> builder)
    {
        builder.ToTable("OutboxMessages");

        builder.HasKey(message => message.Id);

        builder.Property(message => message.Type)
            .IsRequired()
            .HasMaxLength(200);

        builder.Property(message => message.Payload)
            .IsRequired();

        builder.Property(message => message.CreatedAt)
            .IsRequired();

        // Null until the message is sent.
        builder.Property(message => message.SentAt)
            .IsRequired(false);

        // Holds only unsent messages, oldest first, so it stays small as sent messages build up.
        // The column name is left unquoted so the filter is valid in both SQLite and SQL Server.
        builder.HasIndex(message => message.CreatedAt)
            .HasFilter("SentAt IS NULL")
            .HasDatabaseName("IX_OutboxMessages_Unsent");
    }
}
