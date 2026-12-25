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
    public void WrongScope_IsRejected(string scope) =>
        IsValid("https://quotes.example.com", scope).Should().BeFalse();

    private static bool IsValid(string url, string scope) =>
        new ProxyOptionsValidator()
            .Validate(null, new ProxyOptions { BackendBaseUrl = url, BackendScope = scope })
            .Succeeded;
}
