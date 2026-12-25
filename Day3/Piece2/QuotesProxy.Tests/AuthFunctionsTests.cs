using System.Net;
using FluentAssertions;
using static QuotesProxy.Tests.ProxyHarness;

namespace QuotesProxy.Tests;

public sealed class AuthFunctionsTests
{
    private const string LoginJson = """{"email":"a@b.test","password":"secret-password"}""";
    private const string LogoutJson = """{"refreshToken":"secret-refresh"}""";

    private readonly ProxyHarness _proxy = new();

    [Fact]
    public async Task Login_ForwardsTheBody_WithoutAnyToken()
    {
        const string tokens = """{"access_token":"a","refresh_token":"r","expires_in":900}""";
        _proxy.Backend.RespondWith(HttpStatusCode.OK, tokens);

        var result = await _proxy.Auth.LoginAsync(Request(LoginJson), default);

        Read(result).Should().Be((200, tokens));
        _proxy.Credential.Scopes.Should().BeEmpty();
        _proxy.Backend.Requests.Should().Equal(new SentRequest(
            "POST", $"{BackendUrl}/api/auth/login", null, "application/json", LoginJson));
    }

    // A wrong password must stay a 401: Angular shows "Invalid email or password" for it.
    [Fact]
    public async Task Login_WrongPassword_Stays401()
    {
        _proxy.Backend.RespondWith(HttpStatusCode.Unauthorized);

        Read(await _proxy.Auth.LoginAsync(Request(LoginJson), default)).Status.Should().Be(401);
    }

    // Angular's interceptor adds the user's token to logout. The backend needs only the refresh
    // token in the body, so the proxy accepts the header but does not pass it on.
    [Theory]
    [InlineData(null)]
    [InlineData($"Bearer {UserToken}")]
    public async Task Logout_ForwardsTheRefreshToken_ButNotTheUsersToken(string? header)
    {
        _proxy.Backend.RespondWith(HttpStatusCode.NoContent);

        var result = await _proxy.Auth.LogoutAsync(Request(LogoutJson, header), default);

        Read(result).Should().Be((204, string.Empty));
        _proxy.Credential.Scopes.Should().BeEmpty();
        _proxy.Backend.Requests.Should().Equal(new SentRequest(
            "POST", $"{BackendUrl}/api/auth/logout", null, "application/json", LogoutJson));
    }

    [Fact]
    public async Task OversizedBodies_Return413_WithoutCallingTheBackend()
    {
        var body = new string('x', ProxyRequest.MaxBodyBytes + 1);

        Read(await _proxy.Auth.LoginAsync(Request(body), default)).Status.Should().Be(413);
        Read(await _proxy.Auth.LogoutAsync(Request(body), default)).Status.Should().Be(413);
        _proxy.Backend.Requests.Should().BeEmpty();
    }

    [Fact]
    public async Task Failures_NeverLogOrReturnPasswordsOrTokens()
    {
        _proxy.Backend.Respond = () => throw new HttpRequestException("backend down");

        var login = Read(await _proxy.Auth.LoginAsync(Request(LoginJson), default));
        var logout = Read(await _proxy.Auth.LogoutAsync(
            Request(LogoutJson, $"Bearer {UserToken}"), default));

        login.Status.Should().Be(502);
        logout.Status.Should().Be(502);
        _proxy.Logger.Entries.Should().HaveCount(2);

        foreach (var text in _proxy.Logger.Entries.Concat([login.Body, logout.Body]))
        {
            text.Should().NotContain("secret-password")
                .And.NotContain("secret-refresh")
                .And.NotContain(UserToken);
        }
    }
}
