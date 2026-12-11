namespace Piece2.Models;

// A permission granted to one user. Owned by User (like CollectionItem is owned by Collection).
public sealed class UserPermission
{
    // Used by EF Core when loading from the database.
    private UserPermission()
    {
    }

    // Only User creates permissions, so the name has already been validated.
    internal UserPermission(string name)
    {
        Name = name;
    }

    public string Name { get; private set; } = string.Empty;
}
