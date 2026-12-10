using FluentAssertions;
using Piece2.Exceptions;
using Piece2.Models;

namespace Tests.Domain;

public class UserTests
{
    private static User NewUser() => new("user@example.test", "hash");

    [Fact]
    public void Constructor_NewUser_HasNoPermissions()
    {
        var user = NewUser();

        user.Permissions.Should().BeEmpty();
    }

    [Fact]
    public void Constructor_SetsEmailAndPasswordHash()
    {
        var user = new User("user@example.test", "hash");

        user.Email.Should().Be("user@example.test");
        user.PasswordHash.Should().Be("hash");
    }

    [Fact]
    public void GrantPermission_ValidPermission_AddsIt()
    {
        var user = NewUser();

        user.GrantPermission(Permissions.QuotesWrite);

        user.Permissions.Select(p => p.Name)
            .Should().ContainSingle()
            .Which.Should().Be("quotes.write");
    }

    [Fact]
    public void GrantPermission_AllKnownPermissions_AddsEach()
    {
        var user = NewUser();

        foreach (var permission in Permissions.All)
            user.GrantPermission(permission);

        user.Permissions.Select(p => p.Name)
            .Should().BeEquivalentTo(["quotes.write", "quotes.admin"]);
    }

    [Theory]
    [InlineData("quotes.read")]
    [InlineData("Quotes.Write")]
    [InlineData("")]
    [InlineData(" ")]
    public void GrantPermission_UnknownPermission_ThrowsException(string permission)
    {
        var user = NewUser();

        Action act = () => user.GrantPermission(permission);

        act.Should().Throw<UnknownPermissionException>();
        user.Permissions.Should().BeEmpty();
    }

    [Fact]
    public void GrantPermission_Null_ThrowsException()
    {
        var user = NewUser();

        Action act = () => user.GrantPermission(null!);

        act.Should().Throw<UnknownPermissionException>();
    }

    [Fact]
    public void GrantPermission_Duplicate_ThrowsException()
    {
        var user = NewUser();
        user.GrantPermission(Permissions.QuotesWrite);

        Action act = () => user.GrantPermission(Permissions.QuotesWrite);

        act.Should().Throw<DuplicateUserPermissionException>();
        user.Permissions.Should().ContainSingle();
    }

    [Fact]
    public void RevokePermission_ExistingPermission_RemovesOnlyThatPermission()
    {
        var user = NewUser();
        user.GrantPermission(Permissions.QuotesWrite);
        user.GrantPermission(Permissions.QuotesAdmin);

        user.RevokePermission(Permissions.QuotesWrite);

        user.Permissions.Select(p => p.Name)
            .Should().ContainSingle()
            .Which.Should().Be("quotes.admin");
    }

    [Fact]
    public void RevokePermission_NotGranted_ThrowsException()
    {
        var user = NewUser();
        user.GrantPermission(Permissions.QuotesWrite);

        Action act = () => user.RevokePermission(Permissions.QuotesAdmin);

        act.Should().Throw<UserPermissionNotFoundException>();
        user.Permissions.Should().ContainSingle();
    }

    [Fact]
    public void GrantAfterRevoke_AddsPermissionAgain()
    {
        var user = NewUser();
        user.GrantPermission(Permissions.QuotesWrite);
        user.RevokePermission(Permissions.QuotesWrite);

        user.GrantPermission(Permissions.QuotesWrite);

        user.Permissions.Should().ContainSingle();
    }
}
