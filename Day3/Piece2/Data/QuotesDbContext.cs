namespace Piece2.Data;

using Microsoft.EntityFrameworkCore;
using Piece2.Models;


public class QuotesDbContext(DbContextOptions<QuotesDbContext> options) : DbContext(options)
{
    public DbSet<Quote> Quotes { get; set; }

    public DbSet<Collection> Collections { get; set; }

    public DbSet<User> Users { get; set; }

    public DbSet<RefreshToken> RefreshTokens { get; set; }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {

        modelBuilder.Entity<Quote>()
            .Property(quote => quote.IsDeleted)
            .HasDefaultValue(false);

        // Plain text column, not a foreign key: Entra users have no row in Users.
        // Optional, so quotes created before creator tracking stay null.
        modelBuilder.Entity<Quote>()
            .Property(quote => quote.CreatedBy)
            .HasMaxLength(200);

        // Both optional: untagged quotes keep Tag and Category null.
        // No check constraint on Category: adding one in SQLite would rebuild the Quotes table.
        modelBuilder.Entity<Quote>()
            .Property(quote => quote.Tag)
            .HasMaxLength(50);

        modelBuilder.Entity<Quote>()
            .Property(quote => quote.Category)
            .HasMaxLength(20);

        modelBuilder.Entity<RefreshToken>(entity =>
{
    entity.ToTable("RefreshTokens");

    entity.HasKey(token => token.Id);

    entity.Property(token => token.Token)
        .IsRequired();

    entity.HasIndex(token => token.Token)
        .IsUnique();

    entity.Property(token => token.UserId)
        .IsRequired();

    entity.HasOne<User>()
        .WithMany()
        .HasForeignKey(token => token.UserId)
        .OnDelete(DeleteBehavior.Cascade);

    entity.Property(token => token.ExpiresAt)
        .IsRequired();

    entity.HasIndex(token => token.FamilyId);
});

        modelBuilder.Entity<Collection>(collection =>
        {
            collection.ToTable("Collections");
            collection.HasKey(entity => entity.Id);
            collection.Property(entity => entity.Name)
                .IsRequired()
                .HasMaxLength(80);
            // Owner key text ("internal:{sub}" / "entra:{oid}"), same length as Quote.CreatedBy.
            // Not a foreign key: Entra users have no row in Users.
            collection.Property(entity => entity.OwnerId)
                .IsRequired()
                .HasMaxLength(200);
            collection.Property<int>("Version")
                .IsConcurrencyToken();

            collection.OwnsMany(entity => entity.Items, item =>
            {
                item.ToTable("CollectionItems");
                item.WithOwner().HasForeignKey("CollectionId");
                item.HasKey("CollectionId", nameof(CollectionItem.QuoteId));
                item.Property(entity => entity.QuoteId)
                    .ValueGeneratedNever();
                item.Property(entity => entity.AddedAt)
                    .IsRequired();
            });

            collection.Navigation(entity => entity.Items)
                .UsePropertyAccessMode(PropertyAccessMode.Field);
        });

        // Each user owns a list of permissions, stored in the UserPermissions table.
        // Owned rows are loaded automatically whenever a User is loaded.
        modelBuilder.Entity<User>(user =>
        {
            user.OwnsMany(entity => entity.Permissions, permission =>
            {
                permission.ToTable("UserPermissions");
                permission.WithOwner().HasForeignKey("UserId");
                // One row per (user, permission): the same permission cannot be stored twice.
                permission.HasKey("UserId", nameof(UserPermission.Name));
                permission.Property(entity => entity.Name)
                    .IsRequired()
                    .HasMaxLength(100);
            });

            // EF reads and writes the private _permissions list, not the read-only property.
            user.Navigation(entity => entity.Permissions)
                .UsePropertyAccessMode(PropertyAccessMode.Field);
        });
    }
}
