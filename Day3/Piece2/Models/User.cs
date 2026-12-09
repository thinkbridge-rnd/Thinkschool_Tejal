using Piece2.Exceptions;
// Alias: inside User, "Permissions" means the property below, not the static class.
using PermissionCatalog = Piece2.Models.Permissions;

namespace Piece2.Models;

public class User
{
    // New users start with no permissions.
    private readonly List<UserPermission> _permissions = [];

    public Guid Id { get; private set; } = Guid.NewGuid();

    public string Email { get; private set; } = string.Empty;

    public string PasswordHash { get; private set; } = string.Empty;

    private User() { }

    public User(string email, string passwordHash)
    {
        Email = email;
        PasswordHash = passwordHash;
    }

    public IReadOnlyCollection<UserPermission> Permissions => _permissions.AsReadOnly();

    public void GrantPermission(string permission)
    {
        if (!PermissionCatalog.IsKnown(permission))
            throw new UnknownPermissionException(permission);

        if (_permissions.Any(p => p.Name == permission))
            throw new DuplicateUserPermissionException(permission);

        _permissions.Add(new UserPermission(permission));
    }

    public void RevokePermission(string permission)
    {
        var existing = _permissions.FirstOrDefault(p => p.Name == permission);

        if (existing is null)
            throw new UserPermissionNotFoundException(permission);

        _permissions.Remove(existing);
    }
}
