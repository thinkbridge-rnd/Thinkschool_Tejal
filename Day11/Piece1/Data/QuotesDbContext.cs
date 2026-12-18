namespace QuotesApi.Data;
using Microsoft.EntityFrameworkCore;
using QuotesApi.Models;


public class QuotesDbContext(DbContextOptions<QuotesDbContext> options) : DbContext(options)
{
    public DbSet<Author> Authors { get; set; }
    public DbSet<Quote> Quotes { get; set; }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Author>(author =>
        {
            author.Property(a => a.Name)
                .HasMaxLength(100)
                .IsRequired();

            author.Property(a => a.Country)
                .HasMaxLength(100)
                .IsRequired();
        });

        modelBuilder.Entity<Quote>(quote =>
        {
            // One author has many quotes. Deleting an author is restricted
            // while it still has quotes, so quotes are never removed implicitly.
            quote.HasOne(q => q.Author)
                .WithMany(a => a.Quotes)
                .HasForeignKey(q => q.AuthorId)
                .IsRequired()
                .OnDelete(DeleteBehavior.Restrict);

            // Supports range filters such as /api/performance/quotes/by-date.
            quote.HasIndex(q => q.CreatedAt);
        });
    }
}
