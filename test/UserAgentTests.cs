using System.Net;
using System.Net.Http.Headers;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Microsoft.Extensions.DependencyInjection;

namespace SerpApi.Tests;

/// <summary>
/// Usage reporting (SPEC F8 retired, F8b): every request sends the library User-Agent
/// and the library adds no <c>source</c> parameter.
/// </summary>
public class UserAgentTests
{
    private const string NextPageUrl = "https://serpapi.com/search.json?engine=google&q=coffee&start=10";

    [Theory]
    [InlineData("1.1.0", ".NET 10.0.0", "OSX", "Arm64", "serpapi-dotnet/1.1.0 dotnet/10.0.0 (osx; arm64)")]
    [InlineData("1.1.0", ".NET 8.0.11", "LINUX", "X64", "serpapi-dotnet/1.1.0 dotnet/8.0.11 (linux; x64)")]
    [InlineData("1.1.0", ".NET 10.0.0-rc.1.25451.107", "FREEBSD", "X64", "serpapi-dotnet/1.1.0 dotnet/10.0.0-rc.1.25451.107 (freebsd; x64)")]
    [InlineData("1.1.0", ".NET Core 3.1.32", "WINDOWS", "X86", "serpapi-dotnet/1.1.0 dotnet/3.1.32 (windows; x86)")]
    [InlineData("1.1.0", ".NET Framework 4.8.9032.0", "WINDOWS", "X64", "serpapi-dotnet/1.1.0 netframework/4.8.9032.0 (windows; x64)")]
    [InlineData("1.1.0", "Mono 6.12.0.182 (2020-02/6051b710799 Tue Jun 14 15:01:21 EDT 2022)", "LINUX", "Arm", "serpapi-dotnet/1.1.0 mono/6.12.0.182 (linux; arm)")]
    [InlineData("1.1.0", ".NET Native 2.2.12", "WINDOWS", "Arm64", "serpapi-dotnet/1.1.0 netnative/2.2.12 (windows; arm64)")]
    [InlineData("1.2.0-beta.1", ".NET 9.0.0", "ANDROID", "Arm64", "serpapi-dotnet/1.2.0-beta.1 dotnet/9.0.0 (android; arm64)")]
    [InlineData("1.1.0", "", "unknown", "Wasm", "serpapi-dotnet/1.1.0 dotnet/unknown (unknown; wasm)")]
    [InlineData("1 1", ".NET 10.0.0", "My OS (x)", "a;b", "serpapi-dotnet/1-1 dotnet/10.0.0 (my-os--x-; a-b)")]
    public void Format_BuildsUserAgentForEachPlatform(
        string version, string frameworkDescription, string os, string arch, string expected)
    {
        Assert.Equal(expected, SerpApiUserAgent.Format(version, frameworkDescription, os, arch));
    }

    [Theory]
    [InlineData("1.1.0+da3c7c9a1b2c", "1.1.0.0", "1.1.0")]
    [InlineData("1.2.0-beta.1+da3c7c9", "1.2.0.0", "1.2.0-beta.1")]
    [InlineData("1.1.0", "1.1.0.0", "1.1.0")]
    [InlineData(null, "1.1.0.0", "1.1.0")]
    [InlineData(null, null, "unknown")]
    public void LibraryVersion_DropsBuildMetadataAndFourthPart(
        string? informationalVersion, string? assemblyVersion, string expected)
    {
        var version = assemblyVersion is null ? null : new Version(assemblyVersion);
        Assert.Equal(expected, SerpApiUserAgent.LibraryVersion(informationalVersion, version));
    }

    [Fact]
    public void UserAgent_VersionMatchesCsproj()
    {
        var csprojVersion = XDocument.Load(FindCsproj()).Descendants("Version").Single().Value;

        Assert.Equal(csprojVersion, SerpApiUserAgent.LibraryVersion(typeof(SerpApiClient).Assembly));
        Assert.StartsWith($"serpapi-dotnet/{csprojVersion} ", SerpApiClient.UserAgent);
    }

    [Fact]
    public void UserAgent_DescribesRunningProcess()
    {
        // Expected values come from APIs the library does not use, so the test is not circular.
        var os = OperatingSystem.IsWindows() ? "windows"
            : OperatingSystem.IsLinux() ? "linux"
            : OperatingSystem.IsMacOS() ? "osx"
            : OperatingSystem.IsFreeBSD() ? "freebsd"
            : "unknown";
        var arch = RuntimeInformation.OSArchitecture.ToString().ToLowerInvariant();

        // Contains, not EndsWith: a preview runtime appends a suffix such as -rc.1 to the version.
        Assert.Contains($" dotnet/{Environment.Version}", SerpApiClient.UserAgent);
        Assert.EndsWith($" ({os}; {arch})", SerpApiClient.UserAgent);
        Assert.Matches(new Regex(@"^serpapi-dotnet/\d+\.\d+\.\d+\S* dotnet/\d+\.\d+\.\d+\S* \([a-z]+; [a-z0-9]+\)$"), SerpApiClient.UserAgent);
    }

    [Fact]
    public void UserAgent_IsValidHeaderSyntax()
    {
        using var request = new HttpRequestMessage();
        Assert.True(request.Headers.UserAgent.TryParseAdd(SerpApiClient.UserAgent));
        Assert.Equal(3, request.Headers.UserAgent.Count); // two products and one comment
    }

    [Theory]
    [InlineData("SearchAsync", 1)]
    [InlineData("Search", 1)]
    [InlineData("HtmlAsync", 1)]
    [InlineData("MarkdownAsync", 1)]
    [InlineData("SearchArchiveAsync", 1)]
    [InlineData("AccountAsync", 1)]
    [InlineData("LocationAsync", 1)]
    [InlineData("NextPageAsync", 2)]
    [InlineData("SearchPagesAsync", 2)]
    public async Task Request_SendsUserAgentAndNoSource(string method, int expectedRequests)
    {
        var requests = new List<HttpRequestMessage>();
        using var client = new SerpApiClient(new HttpClient(Capture(requests)),
            new SerpApiClientOptions { ApiKey = "dummy_secret_key" });

        await Call(client, method, new Dictionary<string, string> { ["engine"] = "google", ["q"] = "coffee" });

        Assert.Equal(expectedRequests, requests.Count);
        foreach (var request in requests)
        {
            Assert.Equal(SerpApiClient.UserAgent, SentUserAgent(request));
            Assert.DoesNotContain("source", QueryKeys(request.RequestUri!));
        }
        if (expectedRequests == 2)
            Assert.Contains("start=10", requests[1].RequestUri!.Query);
    }

    [Theory]
    [InlineData("SearchAsync")]
    [InlineData("Search")]
    [InlineData("HtmlAsync")]
    [InlineData("MarkdownAsync")]
    public async Task Request_SendsCallerSourceExactlyOnce(string method)
    {
        var requests = new List<HttpRequestMessage>();
        using var client = new SerpApiClient(new HttpClient(Capture(requests)),
            new SerpApiClientOptions { ApiKey = "dummy_secret_key" });

        await Call(client, method, new Dictionary<string, string> { ["engine"] = "google", ["q"] = "coffee", ["source"] = "my-app" });

        var request = Assert.Single(requests);
        Assert.Single(QueryKeys(request.RequestUri!), key => key == "source");
        Assert.Contains("&source=my-app&", request.RequestUri!.Query);
    }

    [Fact]
    public async Task Request_LeavesSharedHttpClientHeadersUntouched()
    {
        var requests = new List<HttpRequestMessage>();
        using var shared = new HttpClient(Capture(requests));
        shared.DefaultRequestHeaders.Add("X-Caller", "kept");
        var options = new SerpApiClientOptions { ApiKey = "dummy_secret_key" };
        var parameters = new Dictionary<string, string> { ["engine"] = "google", ["q"] = "coffee" };

        using (var first = new SerpApiClient(shared, options))
        using (var second = new SerpApiClient(shared, options))
        {
            using var a = await first.SearchAsync(parameters);
            using var b = await second.SearchAsync(parameters);
        }

        Assert.Empty(shared.DefaultRequestHeaders.UserAgent);
        Assert.Equal("X-Caller", Assert.Single(shared.DefaultRequestHeaders).Key);
        Assert.Equal(2, requests.Count);
        Assert.All(requests, request =>
        {
            Assert.Equal(SerpApiClient.UserAgent, SentUserAgent(request));
            Assert.Equal(new[] { "kept" }, request.Headers.GetValues("X-Caller"));
        });
    }

    [Fact]
    public async Task Request_ReplacesDefaultUserAgentOfCallerHttpClient()
    {
        var requests = new List<HttpRequestMessage>();
        using var shared = new HttpClient(Capture(requests));
        shared.DefaultRequestHeaders.UserAgent.ParseAdd("caller-app/2.0");
        using var client = new SerpApiClient(shared, new SerpApiClientOptions { ApiKey = "dummy_secret_key" });

        using var response = await client.AccountAsync();

        Assert.Equal(SerpApiClient.UserAgent, SentUserAgent(Assert.Single(requests)));
        Assert.Equal("caller-app/2.0", shared.DefaultRequestHeaders.UserAgent.ToString());
    }

    [Fact]
    public async Task Request_SendsUserAgentThroughHttpClientFactory()
    {
        var requests = new List<HttpRequestMessage>();
        var services = new ServiceCollection();
        services.AddSerpApi(options => options.ApiKey = "dummy_secret_key")
            .ConfigurePrimaryHttpMessageHandler(() => Capture(requests));
        using var provider = services.BuildServiceProvider();
        var client = provider.GetRequiredService<SerpApiClient>();

        using var response = await client.SearchAsync(new Dictionary<string, string> { ["engine"] = "google", ["q"] = "coffee" });

        var request = Assert.Single(requests);
        Assert.Equal(SerpApiClient.UserAgent, SentUserAgent(request));
        Assert.DoesNotContain("source", QueryKeys(request.RequestUri!));
    }

    private static async Task Call(SerpApiClient client, string method, Dictionary<string, string> parameters)
    {
        switch (method)
        {
            case "SearchAsync":
                (await client.SearchAsync(parameters)).Dispose();
                break;
            case "Search":
                client.Search(parameters).Dispose();
                break;
            case "HtmlAsync":
                await client.HtmlAsync(parameters);
                break;
            case "MarkdownAsync":
                await client.MarkdownAsync(parameters);
                break;
            case "SearchArchiveAsync":
                (await client.SearchArchiveAsync("abc")).Dispose();
                break;
            case "AccountAsync":
                (await client.AccountAsync()).Dispose();
                break;
            case "LocationAsync":
                await client.LocationAsync("Austin", 3);
                break;
            case "NextPageAsync":
                using (var first = await client.SearchAsync(parameters))
                    (await client.NextPageAsync(first))?.Dispose();
                break;
            case "SearchPagesAsync":
                await foreach (var page in client.SearchPagesAsync(parameters, maxPages: 2))
                    page.Dispose();
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(method), method, null);
        }
    }

    // Records each request and answers like SerpApi: locations are an array, searches link a next page.
    private static MockHttpHandler Capture(List<HttpRequestMessage> requests) => new((request, _) =>
    {
        lock (requests) { requests.Add(request); }
        var body = request.RequestUri!.AbsolutePath == "/locations.json"
            ? "[]"
            : $$$"""{"search_metadata":{"id":"abc"},"serpapi_pagination":{"next":"{{{NextPageUrl}}}"}}""";
        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) });
    });

    // The raw header as sent, exactly once: GetValues would split it into product tokens.
    private static string SentUserAgent(HttpRequestMessage request) =>
        Assert.Single(request.Headers.NonValidated["User-Agent"]);

    private static List<string> QueryKeys(Uri uri) =>
        uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Select(pair => Uri.UnescapeDataString(pair.Split('=')[0]))
            .ToList();

    private static string FindCsproj()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var csproj = Path.Combine(dir.FullName, "serpapi", "serpapi.csproj");
            if (File.Exists(csproj))
                return csproj;
        }
        throw new FileNotFoundException("serpapi/serpapi.csproj not found above " + AppContext.BaseDirectory);
    }
}
