using Microsoft.EntityFrameworkCore;

namespace Piece2.Data;

// Two replicas can seed an empty database at the same moment. The unique email index lets only
// one of them insert; the other lands here, reads the new rows and finds nothing left to add.
internal static class SeedRetry
{
    public static async Task<T> RunAsync<T>(QuotesDbContext db, Func<Task<T>> seed)
    {
        try
        {
            return await seed();
        }
        catch (DbUpdateException)
        {
            db.ChangeTracker.Clear();
            return await seed();
        }
    }
}
