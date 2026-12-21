namespace Piece2.Exceptions;

public sealed class UnknownPermissionException(string? permission)
    : Exception($"Permission '{permission}' is not a known permission.")
{
}

public sealed class DuplicateUserPermissionException(string permission)
    : Exception($"User already has permission '{permission}'.")
{
}

public sealed class UserPermissionNotFoundException(string permission)
    : Exception($"User does not have permission '{permission}'.")
{
}
