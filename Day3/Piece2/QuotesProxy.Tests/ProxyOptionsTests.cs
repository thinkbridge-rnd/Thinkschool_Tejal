using FluentAssertions;

namespace QuotesProxy.Tests;

public sealed class ProxyOptionsTests
{
    private const string Scope = "api://backend/.default";

    [Theory]
    [InlineData("https://quotes.example.com")]
    [InlineData("https://quotes.example.com/")]
    [InlineData("http://localhost:5103")]
    public void SafeBackendAddress_IsAccepted(string url) =>
        IsValid(url, Scope).Should().BeTrue();

    [Theory]
    [InlineData("")]
    [InlineData("quotes.example.com")]
    [InlineData("/quotes")] // an absolute file path on Linux
    [InlineData("http://quotes.example.com")] // would send tokens and passwords unencrypted
    [InlineData("ftp://quotes.example.com")]
    [InlineData("https://user:pass@quotes.example.com")]
    [InlineData("https://quotes.example.com/other")]
    [InlineData("https://quotes.example.com?x=1")]
    [InlineData("https://quotes.example.com#x")]
    public void UnsafeBackendAddress_IsRejected(string url) =>
        IsValid(url, Scope).Should().BeFalse();

    [Theory]
    [InlineData("")]
    [InlineData("/.default")]
    [InlineData("api://backend")]
    [InlineData("api://backend/quotes.read")]
    [InlineData(".default")]
    [InlineData("//.default")]
    [InlineData("api:///.default")]
    [InlineData("https:///.default")]
    [InlineData("api:/backend/.default")]
    [InlineData("backend/.default")] // neither a URI nor a client ID
    [InlineData("11111111-2222-3333-4444/.default")] // incomplete client ID
    [InlineData("file:///.default")]
    [InlineData("file:///backend/.default")]
    [InlineData("C:/.default")]
    [InlineData("http://backend.example.com/.default")]
    [InlineData("api://user@backend/.default")]
    [InlineData("api://backend?x=1/.default")]
    [InlineData("api://backend#x/.default")]
    [InlineData("api://back end/.default")]
    [InlineData("api://backend//.default")]
    [InlineData("api://backend/.default/.default")]
    [InlineData("api://backend/.DEFAULT")]
    [InlineData("api://backend/.default/")]
    [InlineData("api://backend/.default ")]
    [InlineData(" api://backend/.default")]
    [InlineData("api://backend/.default\n")]
    [InlineData("api://backend/.default api://other/.default")] // one scope only
    public void WrongScope_IsRejected(string scope) =>
        IsValid("https://quotes.example.com", scope).Should().BeFalse();

    // The identifier forms an Entra app registration can have.
    [Theory]
    [InlineData("api://11111111-2222-3333-4444-555555555555/.default")]
    [InlineData("api://quotes-api/.default")]
    [InlineData("api://11111111-2222-3333-4444-555555555555/quotes-api/.default")]
    [InlineData("https://contoso.onmicrosoft.com/quotes-api/.default")]
    [InlineData("https://quotes.example.com/.default")]
    [InlineData("11111111-2222-3333-4444-555555555555/.default")]
    public void EntraApplicationScope_IsAccepted(string scope) =>
        IsValid("https://quotes.example.com", scope).Should().BeTrue();

    private static bool IsValid(string url, string scope) =>
        new ProxyOptionsValidator()
            .Validate(null, new ProxyOptions { BackendBaseUrl = url, BackendScope = scope })
            .Succeeded;
}
