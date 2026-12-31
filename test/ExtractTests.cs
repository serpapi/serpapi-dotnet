using System.Net;

namespace SerpApi.Tests;

public class ExtractTests
{
    private const string ExtractJson =
        "{\"search_metadata\":{\"id\":\"abc\"},\"page_information\":{\"title\":\"Example Domain\"},\"markdown\":\"# Example Domain\"}";

    private const string SecretKey = "secret_extract_key_42";

    private static (SerpApiClient Client, List<Uri> Requests) CreateClient(
        HttpStatusCode status = HttpStatusCode.OK,
        string body = ExtractJson,
        string apiKey = "test_key")
    {
        var requests = new List<Uri>();
        var handler = new MockHttpHandler((request, ct) =>
        {
            requests.Add(request.RequestUri!);
            return Task.FromResult(new HttpResponseMessage(status)
            {
                Content = new StringContent(body)
            });
        });

        var client = new SerpApiClient(new HttpClient(handler), new SerpApiClientOptions { ApiKey = apiKey });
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
    public async Task ExtractAsync_SendsLowercaseUrl_ForCaseInsensitiveDictionary()
    {
        var (client, requests) = CreateClient();
        using var _ = client;

        using var result = await client.ExtractAsync(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["URL"] = "https://example.com/"
        });

        var query = QueryOf(Assert.Single(requests));
        var url = Assert.Single(query, kv => string.Equals(kv.Key, "url", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(new KeyValuePair<string, string>("url", "https://example.com/"), url);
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

    [Theory]
    [InlineData("output", "md")]
    [InlineData("Output", "html")]
    [InlineData("OUTPUT", "json")]
    public async Task ExtractAsync_SendsExactlyOneJsonOutput(string outputKey, string outputValue)
    {
        var (client, requests) = CreateClient();
        using var _ = client;

        using var result = await client.ExtractAsync(new Dictionary<string, string>
        {
            ["url"] = "https://example.com/",
            [outputKey] = outputValue
        });

        var outputs = QueryOf(Assert.Single(requests))
            .Where(kv => string.Equals(kv.Key, "output", StringComparison.OrdinalIgnoreCase))
            .ToList();
        Assert.Equal(new KeyValuePair<string, string>("output", "json"), Assert.Single(outputs));
    }

    [Fact]
    public async Task ExtractAsync_Http200WithErrorKey_ThrowsPlainSerpApiException()
    {
        var (client, requests) = CreateClient(
            HttpStatusCode.OK,
            "{\"search_metadata\":{\"status\":\"Success\"},\"error\":\"Unsupported content: the URL did not return an HTML document.\"}",
            SecretKey);
        using var _ = client;

        // ThrowsAsync matches the exact type, so this also proves it is not a SerpApiHttpException.
        var ex = await Assert.ThrowsAsync<SerpApiException>(
            () => client.ExtractAsync(new Dictionary<string, string> { ["url"] = "https://httpbin.org/status/404" }));

        Assert.Equal("Unsupported content: the URL did not return an HTML document.", ex.Message);
        Assert.DoesNotContain(SecretKey, ex.ToString());
        Assert.Single(requests);
    }

    [Fact]
    public async Task ExtractAsync_Http400_ThrowsSerpApiHttpException()
    {
        var (client, _) = CreateClient(HttpStatusCode.BadRequest, "{\"error\":\"Invalid url\"}", SecretKey);
        using var __ = client;

        var ex = await Assert.ThrowsAsync<SerpApiHttpException>(
            () => client.ExtractAsync(new Dictionary<string, string> { ["url"] = "not a url" }));

        Assert.Equal(400, ex.StatusCode);
        Assert.Equal("Invalid url", ex.Message);
        Assert.DoesNotContain(SecretKey, ex.ToString());
    }

    [Fact]
    public async Task ExtractAsync_Http401_ThrowsSerpApiKeyException()
    {
        var (client, _) = CreateClient(HttpStatusCode.Unauthorized, "{\"error\":\"Invalid API key. Your API key should be here: https://serpapi.com/manage-api-key\"}", SecretKey);
        using var __ = client;

        var ex = await Assert.ThrowsAsync<SerpApiKeyException>(
            () => client.ExtractAsync(new Dictionary<string, string> { ["url"] = "https://example.com/" }));

        Assert.Contains("Invalid API key", ex.Message);
        Assert.DoesNotContain(SecretKey, ex.ToString());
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
            ["output"] = "md",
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
