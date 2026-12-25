using System.Net;
using System.Net.Http.Headers;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc;
using static QuotesProxy.Tests.ProxyHarness;

namespace QuotesProxy.Tests;

public sealed class QuotesFunctionsTests
{
    private const string Id = "11111111-2222-3333-4444-555555555555";
    private const string QuoteJson = """{"author":"A","text":"T"}""";
    private const string UserHeader = $"Bearer {UserToken}";
    private const string ProxyHeader = $"Bearer {FakeCredential.Token}";

    private readonly ProxyHarness _proxy = new();

    // ---------- GET /api/quotes ----------

    [Theory]
    [InlineData(null)]
    [InlineData(UserHeader)] // a signed-in user's token is not forwarded
    public async Task List_UsesOnlyTheManagedIdentityToken(string? callerHeader)
    {
        _proxy.Backend.RespondWith(HttpStatusCode.OK, """{"items":[]}""");

        var result = await _proxy.Quotes.GetPageAsync(
            Request(authorization: callerHeader, query: "?page=2&size=20"), default);

        Read(result).Should().Be((200, """{"items":[]}"""));
        ((ContentResult)result).ContentType.Should().Be("application/json; charset=utf-8");
        _proxy.Credential.Scopes.Should().Equal(Scope);
        _proxy.Backend.Requests.Should().Equal(new SentRequest(
            "GET", $"{BackendUrl}/api/quotes/protected?page=2&size=20", ProxyHeader, null, null));
    }

    [Fact]
    public async Task List_WithoutPaging_SendsNoQuery()
    {
        await _proxy.Quotes.GetPageAsync(Request(), default);

        _proxy.Backend.Requests.Single().Url.Should().Be($"{BackendUrl}/api/quotes/protected");
    }

    [Theory]
    [InlineData("?page=0", "page")]
    [InlineData("?page=-1", "page")]
    [InlineData("?page=abc", "page")]
    [InlineData("?page=", "page")]
    [InlineData("?page=1&page=2", "page")]
    [InlineData("?page=99999999999", "page")]
    [InlineData("?page=1%26admin%3Dtrue", "page")]
    [InlineData("?size=0", "size")]
    [InlineData("?size=101", "size")]
    [InlineData("?page=1&size=10&admin=true", "query")]
    public async Task List_InvalidQuery_Returns400_WithoutCallingAnything(string query, string field)
    {
        var (status, body) = Read(await _proxy.Quotes.GetPageAsync(Request(query: query), default));

        status.Should().Be(400);
        body.Should().Contain("\"errors\":{\"" + field + "\":[");
        _proxy.Backend.Requests.Should().BeEmpty();
        _proxy.Credential.Scopes.Should().BeEmpty();
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden)]
    public async Task List_BackendRefusesTheProxy_Returns502_WithoutBackendDetails(HttpStatusCode refused)
    {
        _proxy.Backend.RespondWith(refused, """{"detail":"backend-detail"}""");

        var (status, body) = Read(await _proxy.Quotes.GetPageAsync(Request(), default));

        status.Should().Be(502);
        body.Should().NotContain("backend-detail");
    }

    [Fact]
    public async Task List_NoManagedIdentityToken_Returns502_AndLeaksNothing()
    {
        _proxy.Credential.Fails = true;

        var (status, body) = Read(await _proxy.Quotes.GetPageAsync(Request(), default));

        status.Should().Be(502);
        body.Should().NotContain("secret-detail");
        _proxy.Logger.Entries.Should().ContainSingle().Which.Should().NotContain("secret-detail");
        _proxy.Backend.Requests.Should().BeEmpty();
    }

    // ---------- GET /api/quotes/{id} ----------

    [Theory]
    [InlineData(HttpStatusCode.OK)]
    [InlineData(HttpStatusCode.NotFound)]
    public async Task GetById_SendsNoToken_AndKeepsTheStatus(HttpStatusCode backendStatus)
    {
        _proxy.Backend.RespondWith(backendStatus);

        var result = await _proxy.Quotes.GetByIdAsync(
            Request(authorization: UserHeader, query: "?x=1"), Id, default);

        Read(result).Status.Should().Be((int)backendStatus);
        _proxy.Credential.Scopes.Should().BeEmpty();
        _proxy.Backend.Requests.Should().Equal(
            new SentRequest("GET", $"{BackendUrl}/api/quotes/{Id}", null, null, null));
    }

    [Theory]
    [InlineData("protected")]
    [InlineData("latest")]
    [InlineData("123")]
    [InlineData("../auth/login")]
    [InlineData(Id + "/extra")]
    [InlineData(Id + "?admin=true")]
    public async Task InvalidId_Returns404_WithoutCallingTheBackend(string id)
    {
        var request = Request(authorization: UserHeader);

        Read(await _proxy.Quotes.GetByIdAsync(request, id, default)).Status.Should().Be(404);
        Read(await _proxy.Quotes.DeleteAsync(request, id, default)).Status.Should().Be(404);
        _proxy.Backend.Requests.Should().BeEmpty();
    }

    // ---------- POST and DELETE ----------

    [Fact]
    public async Task Create_ForwardsTheUsersTokenAndBody_NotTheManagedIdentity()
    {
        _proxy.Backend.RespondWith(HttpStatusCode.Created, QuoteJson);

        var result = await _proxy.Quotes.CreateAsync(
            Request(QuoteJson, UserHeader, contentType: "application/json; charset=utf-8"), default);

        Read(result).Should().Be((201, QuoteJson));
        _proxy.Credential.Scopes.Should().BeEmpty();
        _proxy.Backend.Requests.Should().Equal(new SentRequest(
            "POST", $"{BackendUrl}/api/quotes", UserHeader, "application/json", QuoteJson));
    }

    [Fact]
    public async Task Delete_ForwardsTheUsersToken_NotTheManagedIdentity()
    {
        _proxy.Backend.RespondWith(HttpStatusCode.NoContent);

        var result = await _proxy.Quotes.DeleteAsync(Request(authorization: UserHeader), Id, default);

        Read(result).Should().Be((204, string.Empty));
        _proxy.Credential.Scopes.Should().BeEmpty();
        _proxy.Backend.Requests.Should().Equal(
            new SentRequest("DELETE", $"{BackendUrl}/api/quotes/{Id}", UserHeader, null, null));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Bearer")]
    [InlineData("Bearer  ")]
    [InlineData("Basic dXNlcjpwYXNz")]
    public async Task Writes_WithoutABearerToken_Return401_WithoutCallingTheBackend(string? header)
    {
        Read(await _proxy.Quotes.CreateAsync(Request(QuoteJson, header), default))
            .Status.Should().Be(401);
        Read(await _proxy.Quotes.DeleteAsync(Request(authorization: header), Id, default))
            .Status.Should().Be(401);

        _proxy.Backend.Requests.Should().BeEmpty();
        _proxy.Credential.Scopes.Should().BeEmpty();
    }

    [Fact]
    public async Task Create_WithTwoAuthorizationHeaders_Returns401()
    {
        var request = Request(QuoteJson);
        request.Headers.Authorization = new[] { UserHeader, "Bearer other" };

        Read(await _proxy.Quotes.CreateAsync(request, default)).Status.Should().Be(401);
        _proxy.Backend.Requests.Should().BeEmpty();
    }

    // The backend's permission and ownership decisions reach the user unchanged.
    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.NotFound)]
    public async Task Writes_KeepTheBackendsDecisionAboutTheUser(HttpStatusCode decision)
    {
        _proxy.Backend.RespondWith(decision);

        Read(await _proxy.Quotes.CreateAsync(Request(QuoteJson, UserHeader), default))
            .Status.Should().Be((int)decision);
        Read(await _proxy.Quotes.DeleteAsync(Request(authorization: UserHeader), Id, default))
            .Status.Should().Be((int)decision);
    }

    [Fact]
    public async Task Create_KeepsBackendValidationErrors()
    {
        const string problem = """{"errors":{"Author":["required"]}}""";
        _proxy.Backend.Respond = () => new HttpResponseMessage(HttpStatusCode.BadRequest)
        {
            Content = new StringContent(problem, new MediaTypeHeaderValue("application/problem+json"))
        };

        var result = await _proxy.Quotes.CreateAsync(Request(QuoteJson, UserHeader), default);

        Read(result).Should().Be((400, problem));
        ((ContentResult)result).ContentType.Should().Be("application/problem+json");
    }

    // ---------- Body checks ----------

    [Theory]
    [InlineData(true)]
    [InlineData(false)] // no Content-Length: the limit is enforced while reading
    public async Task Create_BodyOverTheLimit_Returns413_WithoutCallingTheBackend(bool sendLength)
    {
        var body = new string('x', ProxyRequest.MaxBodyBytes + 1);

        var result = await _proxy.Quotes.CreateAsync(
            Request(body, UserHeader, sendLength: sendLength), default);

        Read(result).Status.Should().Be(413);
        _proxy.Backend.Requests.Should().BeEmpty();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Create_BodyExactlyAtTheLimit_IsForwardedWhole(bool sendLength)
    {
        var body = new string('x', ProxyRequest.MaxBodyBytes);

        await _proxy.Quotes.CreateAsync(Request(body, UserHeader, sendLength: sendLength), default);

        _proxy.Backend.Requests.Single().Body.Should().Be(body);
    }

    [Fact]
    public async Task Create_NotJson_Returns415_WithoutCallingTheBackend()
    {
        var result = await _proxy.Quotes.CreateAsync(
            Request("author=A", UserHeader, contentType: "application/x-www-form-urlencoded"), default);

        Read(result).Status.Should().Be(415);
        _proxy.Backend.Requests.Should().BeEmpty();
    }

    // ---------- Backend failures ----------

    [Fact]
    public async Task BackendUnreachable_Returns502_Once_AndLeaksNothing()
    {
        _proxy.Backend.Respond = () => throw new HttpRequestException("secret-detail");

        var (status, body) = Read(
            await _proxy.Quotes.CreateAsync(Request(QuoteJson, UserHeader), default));

        status.Should().Be(502);
        body.Should().NotContain("secret-detail");
        _proxy.Backend.Requests.Should().ContainSingle("a write must never be repeated");
        _proxy.Logger.Entries.Should().ContainSingle()
            .Which.Should().NotContain("secret-detail").And.NotContain(UserToken);
    }

    [Fact]
    public async Task BackendTimeout_Returns504()
    {
        _proxy.Backend.Respond = () => throw new TaskCanceledException("timeout");

        Read(await _proxy.Quotes.GetPageAsync(Request(), default)).Status.Should().Be(504);
    }

    [Fact]
    public async Task CallerDisconnects_IsNotReportedAsATimeout()
    {
        using var disconnected = new CancellationTokenSource();
        _proxy.Backend.Respond = () =>
        {
            disconnected.Cancel();
            throw new TaskCanceledException();
        };

        var act = () => _proxy.Quotes.GetByIdAsync(Request(), Id, disconnected.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
        _proxy.Logger.Entries.Should().BeEmpty();
    }

    [Fact]
    public async Task BackendRedirect_Returns502_InsteadOfPassingItOn()
    {
        _proxy.Backend.RespondWith(HttpStatusCode.Redirect);

        Read(await _proxy.Quotes.GetByIdAsync(Request(), Id, default)).Status.Should().Be(502);
    }

    [Fact]
    public async Task BackendServerError_KeepsItsStatus()
    {
        _proxy.Backend.RespondWith(HttpStatusCode.InternalServerError, """{"title":"error"}""");

        Read(await _proxy.Quotes.GetPageAsync(Request(), default))
            .Should().Be((500, """{"title":"error"}"""));
    }
}
