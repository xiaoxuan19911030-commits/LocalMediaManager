using System.Net;
using System.Text;
using Xunit;

namespace LocalMediaManager.Bridge.Tests;

public sealed class ActorProfileProviderTests
{
    [Fact]
    public async Task AmaneUsesExactActorSearchThenIndependentScrapeTaskAndMapsProfile()
    {
        var requests = new List<string>();
        var provider = new AmaneActorProfileProvider(Factory(request => {
            Assert.Equal("Bearer", request.Headers.Authorization?.Scheme);
            Assert.Equal("test-token", request.Headers.Authorization?.Parameter);
            string path = request.RequestUri!.PathAndQuery;
            requests.Add(request.Method + " " + path);
            return path switch {
                "/api/actors?search=%E6%9E%B6%E7%A9%BA%20%E8%8A%B1%E5%AD%90&limit=100" => Ok("""{"items":[{"id":12,"name":"架空花子","aliases":["花子"]}],"total":1}""", "application/json"),
                "/api/tasks/batch/submit" => Ok("""{"submitted":1,"missing":0,"skipped":0,"task_ids":[70]}""", "application/json"),
                "/api/tasks/70" => Ok("""{"id":70,"type":"actor_scrape","status":"done","payload":{"actor_id":12},"result":{"type":"actor_scrape","field_sources":{"birthday":"minnano","height":"javdb"},"outcomes":[{"site":"minnano","outcome":"success","reason":"ok"}]}}""", "application/json"),
                "/api/actors/12" => Ok("""{"id":12,"name":"架空花子","aliases":["花子"],"birthday":"1990-02-03","height":162,"cup":"C","birthplace":"Tokyo","overview":"Bio","gender":"female","field_sources":{"birthday":"minnano"},"image_urls":["/api/resources/avatar"],"source_urls":{}}""", "application/json"),
                _ => throw new InvalidOperationException("Unexpected Amane actor request: " + path),
            };
        }));

        IReadOnlyList<ActorProfileCandidate> candidates = await provider.SearchAsync("架空 花子", ["花子"],
            new(true, 1, "http://amane.test/", 35, 0, "test-token", true, true), CancellationToken.None);

        ActorProfileCandidate result = Assert.Single(candidates);
        Assert.Equal("Amane", result.Source);
        Assert.Equal("1990-02-03", result.Profile.BirthDate);
        Assert.Equal(162, result.Profile.HeightCm);
        Assert.Equal("Tokyo", result.Profile.BirthPlace);
        Assert.Equal(2, result.Profile.Gender);
        Assert.Equal("http://amane.test/api/resources/avatar", result.Profile.AvatarUrl);
        Assert.Contains("TaskId=70", result.Diagnostic);
        Assert.Contains("minnano:success/ok", result.Diagnostic);
        Assert.Contains("POST /api/tasks/batch/submit", requests);
    }

    [Fact]
    public async Task AmaneRefusesAmbiguousExactActorMatchesWithoutSubmittingTask()
    {
        int posts = 0;
        var provider = new AmaneActorProfileProvider(Factory(request => {
            if (request.Method == HttpMethod.Post) posts++;
            return Ok("""{"items":[{"id":12,"name":"架空花子","aliases":[]},{"id":13,"name":"花子","aliases":["架空花子"]}],"total":2}""", "application/json");
        }));

        InvalidOperationException error = await Assert.ThrowsAsync<InvalidOperationException>(() => provider.SearchAsync("架空花子", [],
            new(true, 1, "http://amane.test/", 35, 0, "", true, true), CancellationToken.None));
        Assert.Contains("无法确认唯一身份", error.Message);
        Assert.Equal(0, posts);
    }

    [Fact]
    public async Task MinnanoExactNameParsesBirthdayHeightCupAndAliases()
    {
        string search = """<a href="/actress/profile/123">架空 花子</a><a href="/actress/profile/456">同名 別人</a>""";
        string detail = """
            <meta property="og:image" content="https://img.test/a.jpg">
            <div>生年月日：1992-03-04</div><div>身長：165cm</div><div>カップ：C</div>
            <a href="/actress/alias">花子</a>
            """;
        var provider = new MinnanoActorProfileProvider(Factory(request => request.RequestUri!.AbsolutePath.Contains("search_result") ? Ok(search) : Ok(detail)));
        IReadOnlyList<ActorProfileCandidate> result = await provider.SearchAsync("架空 花子", [], SettingsDefaults.Minnano with { Enabled = true }, CancellationToken.None);
        Assert.Single(result);
        Assert.Equal("1992-03-04", result[0].Profile.BirthDate);
        Assert.Equal(165, result[0].Profile.HeightCm);
        Assert.Equal("C", result[0].Profile.Cup);
    }

    [Fact]
    public async Task MinnanoDoesNotMergeSameLookingDifferentName()
    {
        var provider = new MinnanoActorProfileProvider(Factory(_ => Ok("""<a href="/actress/profile/456">同名 別人</a>""")));
        Assert.Empty(await provider.SearchAsync("架空 花子", [], SettingsDefaults.Minnano with { Enabled = true }, CancellationToken.None));
    }

    [Fact]
    public async Task WikipediaExactPageExtractsStructuredFieldsAndShortDescription()
    {
        string json = """
            {"query":{"pages":[
              {"title":"架空花子","fullurl":"https://ja.wikipedia.org/wiki/test","extract":"架空花子（1992年3月4日 - ）は、日本の俳優。出身地は東京都。身長 165 cm。"},
              {"title":"架空花子 (曖昧さ回避)","fullurl":"https://ja.wikipedia.org/wiki/dis","extract":"同名の人物の曖昧さ回避ページ。"}
            ]}}
            """;
        var provider = new WikipediaJpActorProfileProvider(Factory(_ => Ok(json, "application/json")));
        IReadOnlyList<ActorProfileCandidate> result = await provider.SearchAsync("架空花子", [], SettingsDefaults.WikipediaJp with { Enabled = true }, CancellationToken.None);
        Assert.Single(result);
        Assert.Equal("1992-03-04", result[0].Profile.BirthDate);
        Assert.Equal(165, result[0].Profile.HeightCm);
        Assert.Contains("東京都", result[0].Profile.BirthPlace);
        Assert.True(result[0].Profile.Description!.Length < 500);
    }

    [Fact]
    public async Task WikipediaDisambiguationAndNonTargetPagesAreRejected()
    {
        string json = """{"query":{"pages":[{"title":"別人","fullurl":"https://ja.wikipedia.org/wiki/x","extract":"架空の人物。"},{"title":"架空花子","fullurl":"https://ja.wikipedia.org/wiki/y","extract":"同名の人物の曖昧さ回避ページ。"}]}}""";
        var provider = new WikipediaJpActorProfileProvider(Factory(_ => Ok(json, "application/json")));
        Assert.Empty(await provider.SearchAsync("架空花子", [], SettingsDefaults.WikipediaJp with { Enabled = true }, CancellationToken.None));
    }

    private static FakeFactory Factory(Func<HttpRequestMessage, HttpResponseMessage> handler) => new(handler);
    private static HttpResponseMessage Ok(string value, string mediaType = "text/html") => new(HttpStatusCode.OK) { Content = new StringContent(value, Encoding.UTF8, mediaType) };
    private sealed class FakeFactory(Func<HttpRequestMessage, HttpResponseMessage> handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(new Handler(handler));
    }
    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> handler) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            HttpResponseMessage response = handler(request); response.RequestMessage = request; return Task.FromResult(response);
        }
    }
}
