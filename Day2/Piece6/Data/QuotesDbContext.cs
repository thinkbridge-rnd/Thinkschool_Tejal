namespace Piece6.Data;
using Microsoft.EntityFrameworkCore;
using Piece6.Models;


public class QuotesDbContext(DbContextOptions<QuotesDbContext> options) : DbContext(options)
{
    public DbSet<Quote> Quotes { get; set; }

    public DbSet<Collection> Collections { get; set; }

    public DbSet<User> Users { get; set; }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Quote>()
            .Property(quote => quote.IsDeleted)
            .HasDefaultValue(false);

        modelBuilder.Entity<Collection>(collection =>
        {
            collection.ToTable("Collections");
            collection.HasKey(entity => entity.Id);
            collection.Property(entity => entity.Name)
                .IsRequired()
                .HasMaxLength(80);
            collection.Property(entity => entity.OwnerId)
                .IsRequired();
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
    }
}
