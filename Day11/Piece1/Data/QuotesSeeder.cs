using Microsoft.EntityFrameworkCore;
using QuotesApi.Models;

namespace QuotesApi.Data;

/// <summary>
/// Deterministic Performance Day test data: 500 authors x 20 quotes = 10,000 quotes.
/// The fixed seed and fixed base date mean every run produces identical data.
/// Runs only when the Authors table is empty, so restarts never duplicate data.
/// </summary>
public static class QuotesSeeder
{
    public const int Seed = 42;
    public const int AuthorCount = 500;
    public const int QuotesPerAuthor = 20;

    private static readonly DateTime BaseDate =
        new(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    private static readonly string[] FirstNames =
    [
        "Amara", "Benjamin", "Chen", "Daniela", "Elif", "Farid", "Grace", "Hiroshi",
        "Ingrid", "Javier", "Kofi", "Lena", "Mateo", "Nadia", "Oliver", "Priya",
        "Quentin", "Rosa", "Samuel", "Tanvi", "Umar", "Valentina", "William", "Ximena",
        "Yusuf", "Zara", "Aarav", "Beatriz", "Carlos", "Dmitri", "Emma", "Fatima",
        "Gabriel", "Hana", "Isaac", "Julia", "Kenji", "Lucia", "Marcus", "Noor",
        "Oscar", "Paula", "Rahul", "Sofia", "Thomas", "Ursula", "Victor", "Wei",
        "Yara", "Zoltan"
    ];

    private static readonly string[] LastNames =
    [
        "Adeyemi", "Bauer", "Castillo", "Dubois", "Eriksson", "Fernandes", "Gupta",
        "Hansen", "Ibrahim", "Jansen", "Kowalski", "Larsen", "Moreau", "Nakamura",
        "Okafor", "Patel", "Quinn", "Rossi", "Schmidt", "Tanaka", "Ueda", "Varga",
        "Walker", "Xu", "Yilmaz", "Zhang", "Andersson", "Bianchi", "Costa", "Deshmukh",
        "Evans", "Fischer", "Garcia", "Horvat", "Iyer", "Jovanovic", "Kim", "Lopez",
        "Mensah", "Novak", "Oliveira", "Petrov", "Reyes", "Silva", "Takahashi",
        "Usman", "Van Dijk", "Wojcik", "Yamamoto", "Zielinski"
    ];

    private static readonly string[] Countries =
    [
        "India", "United States", "United Kingdom", "Germany", "France", "Japan",
        "Brazil", "Nigeria", "Canada", "Australia", "Mexico", "Italy", "Spain",
        "Sweden", "Netherlands", "South Korea", "Kenya", "Poland", "Turkey",
        "Argentina", "Egypt", "Norway", "Ghana", "Portugal", "Singapore"
    ];

    private static readonly string[] Openings =
    [
        "The secret of", "The beginning of", "The true measure of", "The hardest part of",
        "The quiet power of", "The reward for", "The habit of", "The courage behind",
        "The price of", "The art of"
    ];

    private static readonly string[] Subjects =
    [
        "progress", "learning", "patience", "kindness", "good work", "simplicity",
        "curiosity", "leadership", "change", "discipline", "honesty", "friendship"
    ];

    private static readonly string[] Endings =
    [
        "is showing up every single day.", "is found in small, steady steps.",
        "begins the moment you stop waiting.", "is rarely seen but always felt.",
        "grows when it is shared with others.", "is choosing it again tomorrow.",
        "lies in asking one more question.", "is earned, never given.",
        "starts with listening carefully.", "outlasts every shortcut."
    ];

    public static async Task SeedAsync(
        QuotesDbContext db, ILogger logger, CancellationToken ct = default)
    {
        if (await db.Authors.AnyAsync(ct))
        {
            logger.LogInformation("Seeding skipped: Authors table already has data.");
            return;
        }

        var random = new Random(Seed);

        // Unique "First Last" names: shuffle all combinations deterministically
        // and take the first 500, so each name maps to exactly one author.
        var names = FirstNames
            .SelectMany(_ => LastNames, (first, last) => $"{first} {last}")
            .ToArray();
        random.Shuffle(names);

        var authors = new List<Author>(AuthorCount);

        for (var a = 0; a < AuthorCount; a++)
        {
            var author = new Author
            {
                Name = names[a],
                Country = Countries[random.Next(Countries.Length)]
            };

            for (var q = 0; q < QuotesPerAuthor; q++)
            {
                author.Quotes.Add(new Quote
                {
                    Text = $"{Openings[random.Next(Openings.Length)]} " +
                           $"{Subjects[random.Next(Subjects.Length)]} " +
                           $"{Endings[random.Next(Endings.Length)]}",
                    CreatedAt = BaseDate.AddMinutes(random.Next(0, 2 * 365 * 24 * 60))
                });
            }

            authors.Add(author);
        }

        await using var transaction = await db.Database.BeginTransactionAsync(ct);

        db.Authors.AddRange(authors);
        await db.SaveChangesAsync(ct);

        await transaction.CommitAsync(ct);

        db.ChangeTracker.Clear();

        logger.LogInformation(
            "Seeded {AuthorCount} authors and {QuoteCount} quotes (seed {Seed}).",
            AuthorCount, AuthorCount * QuotesPerAuthor, Seed);
    }
}
