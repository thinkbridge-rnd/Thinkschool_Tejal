namespace QuotesApi.Models;

public class Quote
{
    public Guid Id { get; private set; } = Guid.NewGuid();
    public string Author { get; set; } = string.Empty;
    public string Text { get; set; } = string.Empty;
}