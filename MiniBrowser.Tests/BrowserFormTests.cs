using MiniBrowser;
using Xunit;

namespace MiniBrowser.Tests;

public class BrowserFormTests
{
    [Fact]
    public void NormalizeUrl_AddsHttpsForPlainHostnames()
    {
        var result = BrowserForm.NormalizeUrlForTest("sberbank.ru");

        Assert.Equal("https://sberbank.ru", result);
    }

    [Fact]
    public void NormalizeUrl_PreservesExplicitScheme()
    {
        var result = BrowserForm.NormalizeUrlForTest("http://example.com");

        Assert.Equal("http://example.com", result);
    }

    [Fact]
    public void IsTrustedDomain_AllowsSubdomainsOfTrustedHosts()
    {
        var form = new BrowserForm();

        Assert.True(form.IsTrustedDomainForTest("https://www.sberbank.ru"));
        Assert.True(form.IsTrustedDomainForTest("https://login.gosuslugi.ru"));
        Assert.False(form.IsTrustedDomainForTest("https://evil.example.org"));
    }

    [Fact]
    public void IsTrustedDomain_AllowsInternalNavigationTargets()
    {
        var form = new BrowserForm();

        Assert.True(form.IsTrustedDomainForTest("about:blank"));
    }

    [Fact]
    public void LoadCertificateMapFromFile_ReadsConfiguredDomains()
    {
        var tempConfigPath = Path.Combine(Path.GetTempPath(), $"mini-browser-cert-map-{Guid.NewGuid():N}.json");
        var certPath = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "russian_trusted_sub_ca.cer");
        File.WriteAllText(tempConfigPath, $$"""
        {
          "domains": {
            "sberbank.com": ["{{certPath.Replace('\\', '/') }}"]
          }
        }
        """);

        var map = BrowserForm.LoadCertificateMapFromFileForTest(tempConfigPath);

        Assert.True(map.ContainsKey("sberbank.com"));
        File.Delete(tempConfigPath);
    }

    [Fact]
    public void RewriteHtmlForProxy_RewritesRelativeLinks()
    {
        var html = "<a href=\"/about\">About</a><img src=\"/logo.png\" />";
        var result = BrowserForm.RewriteHtmlForProxyForTest(html, "http://127.0.0.1:18080/", "https://sberbank.com");

        Assert.Contains("http://127.0.0.1:18080/proxy?target=", result);
    }

    [Fact]
    public void PrepareHtmlForDisplay_AddsBaseTagAndFallbackForEmptyContent()
    {
        var result = BrowserForm.PrepareHtmlForDisplayForTest("", "https://sberbank.ru");

        Assert.Contains("<base href=\"https://sberbank.ru/", result);
        Assert.Contains("Содержимое страницы не получено", result);
    }

    [Fact]
    public void ShouldInterceptRequest_AllowsTrustedDomainResourcesOnly()
    {
        var form = new BrowserForm();

        Assert.True(form.ShouldInterceptRequestForTest("https://sberbank.ru/app.js"));
        Assert.False(form.ShouldInterceptRequestForTest("https://evil.example.org/app.js"));
    }

    [Fact]
    public void GetContentTypeForTest_ReturnsExpectedMimeTypes()
    {
        var form = new BrowserForm();

        Assert.Equal("text/html; charset=utf-8", form.GetContentTypeForTest("https://sberbank.ru/"));
        Assert.Equal("text/css; charset=utf-8", form.GetContentTypeForTest("https://sberbank.ru/app.css"));
        Assert.Equal("application/javascript; charset=utf-8", form.GetContentTypeForTest("https://sberbank.ru/app.js"));
    }

    [Fact]
    public void DiscoverCertificateFiles_FindsCerFilesInDirectory()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"mini-browser-certs-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        var certPath = Path.Combine(tempDir, "test.cer");
        File.WriteAllText(certPath, "placeholder");

        var files = BrowserForm.DiscoverCertificateFilesForTest(tempDir);

        Assert.Contains(certPath, files);
        Directory.Delete(tempDir, recursive: true);
    }

    [Fact]
    public void LoadCertificateFromFile_AllowsPemCertificateParsing()
    {
        var certPath = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "russian_trusted_sub_ca.cer");
        var cert = BrowserForm.LoadCertificateFromFileForTest(certPath);

        Assert.NotNull(cert);
        Assert.NotEmpty(cert.Subject);
    }
}
