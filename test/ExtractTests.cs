using System.Net;

namespace SerpApi.Tests;

public class ExtractTests
{
    private const string ExtractJson =
        "{\"search_metadata\":{\"id\":\"abc\"},\"page_information\":{\"title\":\"Example Domain\"},\"markdown\":\"# Example Domain\"}";

    private static (SerpApiClient Client, List<Uri> Requests) CreateClient()
    {
        var requests = new List<Uri>();
        var handler = new MockHttpHandler((request, ct) =>
        {
            requests.Add(request.RequestUri!);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(ExtractJson)
            });
        });

        var client = new SerpApiClient(new HttpClient(handler), new SerpApiClientOptions { ApiKey = "test_key" });
        return (client, requests);
    }

    private static List<KeyValuePair<string, string>> QueryOf(Uri uri) =>
        uri.Query.TrimStart('?')
            .Split('&')
            .Select(pair => pair.Split(new[] { '=' }, 2))
            .Select(kv => new KeyValuePair<string, string>(
                Uri.UnescapeDataString(kv[0]),
                kv.Length > 1 ? Uri.UnescapeDataString(kv[1]) : ""))
            .ToList();

    [Fact]
    public async Task ExtractAsync_SendsExtractEngineAndEscapedUrl()
    {
        var (client, requests) = CreateClient();
        using var _ = client;

        using var result = await client.ExtractAsync(new Dictionary<string, string>
        {
            ["url"] = "https://example.com/a b?x=1&y=2"
        });

        var uri = Assert.Single(requests);
        Assert.Equal("https://serpapi.com/search", uri.GetLeftPart(UriPartial.Path));
        Assert.Contains("url=https%3A%2F%2Fexample.com%2Fa%20b%3Fx%3D1%26y%3D2", uri.AbsoluteUri);

        var query = QueryOf(uri);
        Assert.Contains(new KeyValuePair<string, string>("engine", "extract"), query);
        Assert.Contains(new KeyValuePair<string, string>("url", "https://example.com/a b?x=1&y=2"), query);
        Assert.Contains(new KeyValuePair<string, string>("output", "json"), query);
        Assert.Contains(new KeyValuePair<string, string>("api_key", "test_key"), query);

        Assert.NotNull(result["page_information"]);
    }

    [Fact]
    public async Task ExtractAsync_PassesExtraParametersThrough()
    {
        var (client, requests) = CreateClient();
        using var _ = client;

        using var result = await client.ExtractAsync(new Dictionary<string, string>
        {
            ["url"] = "https://books.toscrape.com/",
            ["mode"] = "crawl",
            ["max_pages"] = "3",
            ["max_depth"] = "1",
            ["timeout"] = "5000"
        });

        var query = QueryOf(Assert.Single(requests));
        Assert.Contains(new KeyValuePair<string, string>("mode", "crawl"), query);
        Assert.Contains(new KeyValuePair<string, string>("max_pages", "3"), query);
        Assert.Contains(new KeyValuePair<string, string>("max_depth", "1"), query);
        // "timeout" is the API-side fetch timeout in ms, not the client HTTP timeout.
        Assert.Contains(new KeyValuePair<string, string>("timeout", "5000"), query);
    }

    [Theory]
    [InlineData("engine")]
    [InlineData("Engine")]
    [InlineData("ENGINE")]
    public async Task ExtractAsync_ReplacesCallerEngine(string engineKey)
    {
        var (client, requests) = CreateClient();
        using var _ = client;

        using var result = await client.ExtractAsync(new Dictionary<string, string>
        {
            ["url"] = "https://example.com/",
            [engineKey] = "google"
        });

        var engines = QueryOf(Assert.Single(requests))
            .Where(kv => string.Equals(kv.Key, "engine", StringComparison.OrdinalIgnoreCase))
            .ToList();
        var engine = Assert.Single(engines);
        Assert.Equal(new KeyValuePair<string, string>("engine", "extract"), engine);
    }

    [Fact]
    public async Task ExtractAsync_DoesNotMutateCallerParameters()
    {
        var (client, _) = CreateClient();
        using var __ = client;

        var parameters = new Dictionary<string, string>
        {
            ["url"] = "https://example.com/",
            ["engine"] = "google",
            ["mode"] = "map"
        };
        var snapshot = new Dictionary<string, string>(parameters);

        using var result = await client.ExtractAsync(parameters);

        Assert.Equal(snapshot, parameters);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task ExtractAsync_ThrowsWithoutUrl_BeforeAnyHttpCall(string? url)
    {
        var (client, requests) = CreateClient();
        using var _ = client;

        var parameters = new Dictionary<string, string> { ["mode"] = "map" };
        if (url is not null)
            parameters["url"] = url;

        var ex = await Assert.ThrowsAsync<ArgumentException>(() => client.ExtractAsync(parameters));

        Assert.Contains("url parameter is required by the extract API", ex.Message);
        Assert.Empty(requests);
    }

    [Fact]
    public async Task ExtractAsync_ThrowsOnNullParameters()
    {
        var (client, requests) = CreateClient();
        using var _ = client;

        var ex = await Assert.ThrowsAsync<ArgumentNullException>(() => client.ExtractAsync(null!));

        Assert.Equal("parameters", ex.ParamName);
        Assert.Empty(requests);
    }

    [Fact]
    public void Extract_SyncWrapperWorks()
    {
        var (client, requests) = CreateClient();
        using var _ = client;

        using var result = client.Extract(new Dictionary<string, string> { ["url"] = "https://example.com/" });

        Assert.Contains(new KeyValuePair<string, string>("engine", "extract"), QueryOf(Assert.Single(requests)));
        Assert.NotNull(result["page_information"]);
    }
}
