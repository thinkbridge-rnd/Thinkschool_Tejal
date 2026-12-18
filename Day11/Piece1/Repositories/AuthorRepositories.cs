using QuotesApi.Data;
using QuotesApi.Models;
using Microsoft.EntityFrameworkCore;


namespace QuotesApi.Repositories;


public class AuthorRepositories : IAuthorRepositories
{
    private readonly QuotesDbContext _context;
    public AuthorRepositories(QuotesDbContext context)
    {
        _context = context;
    }


    public async  Task<List<Author>> GetAuthorsAsync()
    {
        return await _context.Authors.AsNoTracking().ToListAsync();
    }
}
