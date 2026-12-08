using Microsoft.EntityFrameworkCore;
using QuotesApi.Data;
using QuotesApi.Models;

namespace QuotesApi.Repositories;

public sealed class CollectionRepository(QuotesDbContext context)
    : ICollectionRepository
{
    public Task<Collection?> GetByIdAsync(Guid id, CancellationToken ct) =>
        context.Collections
            .Include(collection => collection.Items)
            .FirstOrDefaultAsync(collection => collection.Id == id, ct);

    public async Task<Collection> AddAsync(
        Collection collection,
        CancellationToken ct)
    {
        context.Collections.Add(collection);
        await context.SaveChangesAsync(ct);
        return collection;
    }

    public async Task UpdateAsync(
        Collection collection,
        CancellationToken ct)
    {
        if (context.Entry(collection).State == EntityState.Detached)
            throw new InvalidOperationException(
                "The collection must be loaded by this repository before it can be updated.");

        await context.SaveChangesAsync(ct);
    }

    public async Task<bool> DeleteAsync(Guid id, CancellationToken ct)
    {
        var collection = await context.Collections
            .FirstOrDefaultAsync(entity => entity.Id == id, ct);

        if (collection is null)
            return false;

        context.Collections.Remove(collection);
        await context.SaveChangesAsync(ct);
        return true;
    }
}
