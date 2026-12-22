namespace Piece2.Commands;

// Write-side input for creating a quote. Values are passed to Quote.Create unchanged,
// so trimming and validation stay in the domain model.
public sealed record CreateQuoteCommand(string? Author, string? Text);
