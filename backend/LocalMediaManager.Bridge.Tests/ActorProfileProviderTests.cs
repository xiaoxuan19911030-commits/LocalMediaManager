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
        int actorReads = 0;
        var provider = new AmaneActorProfileProvider(Factory(request => {
            Assert.Equal("Bearer", request.Headers.Authorization?.Scheme);
            Assert.Equal("test-token", request.Headers.Authorization?.Parameter);
            string path = request.RequestUri!.PathAndQuery;
            requests.Add(request.Method + " " + path);
            if (path == "/api/actors/12") {
                actorReads++;
                return actorReads == 1
                    ? Ok("""{"id":12,"name":"架空花子","aliases":["花子"],"image_urls":[],"source_urls":{}}""", "application/json")
                    : Ok("""{"id":12,"name":"架空花子","aliases":["花子"],"birthday":"1990-02-03","height":162,"cup":"C","birthplace":"Tokyo","overview":"Bio","gender":"female","field_sources":{"birthday":"minnano"},"image_urls":["/api/resources/avatar"],"source_urls":{}}""", "application/json");
            }
            return path switch {
                "/api/actors?search=%E6%9E%B6%E7%A9%BA%20%E8%8A%B1%E5%AD%90&limit=100" => Ok("""{"items":[{"id":12,"name":"架空花子","aliases":["花子"]}],"total":1}""", "application/json"),
                "/api/tasks/batch/submit" => Ok("""{"submitted":1,"missing":0,"skipped":0,"task_ids":[70]}""", "application/json"),
                "/api/tasks/70" => Ok("""{"id":70,"type":"actor_scrape","status":"done","payload":{"actor_id":12},"result":{"type":"actor_scrape","field_sources":{"birthday":"minnano","height":"javdb"},"outcomes":[{"site":"minnano","outcome":"success","reason":"ok"}]}}""", "application/json"),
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
    public async Task AmaneFastPathReturnsExistingCachedProfileWithoutSubmittingScrapeTask()
    {
        var requests = new List<string>();
        var provider = new AmaneActorProfileProvider(Factory(request => {
            string path = request.RequestUri!.PathAndQuery;
            requests.Add(request.Method + " " + path);
            return path switch {
                "/api/actors?search=%E6%9E%B6%E7%A9%BA%E8%8A%B1%E5%AD%90&limit=100" => Ok("""{"items":[{"id":12,"name":"架空花子","aliases":[]}],"total":1}""", "application/json"),
                "/api/actors/12" => Ok("""{"id":12,"name":"架空花子","aliases":["花子"],"birthday":"1990-02-03","height":162,"cup":"C","image_urls":["/api/resources/avatar"],"source_urls":{}}""", "application/json"),
                _ => throw new InvalidOperationException("Unexpected request: " + path),
            };
        }));

        ActorProfileCandidate result = Assert.Single(await provider.SearchAsync("架空花子", [],
            new(true, 1, "http://amane.test/", 35, 0, "test-token", true, true), CancellationToken.None));
        Assert.Equal("http://amane.test/api/resources/avatar", result.Profile.AvatarUrl);
        Assert.DoesNotContain(requests, r => r.StartsWith("POST ", StringComparison.Ordinal));
    }

    [Fact]
    public async Task MetaTubeActorProfileProviderResolvesAvatarAndDetail()
    {
        var provider = new MetaTubeActorProfileProvider(Factory(request => {
            string path = request.RequestUri!.PathAndQuery;
            return path switch {
                "/v1/actors/search?q=%E6%B6%BC%E6%A3%AE%E3%82%8C%E3%82%80&fallback=True" => Ok("""{"data":[{"id":"涼森れむ","name":"涼森れむ","provider":"Gfriends","images":["https://cdn.example/remu.jpg"]}]}""", "application/json"),
                "/v1/actors/Gfriends/%E6%B6%BC%E6%A3%AE%E3%82%8C%E3%82%80?lazy=True" => Ok("""{"data":{"id":"涼森れむ","name":"涼森れむ","provider":"Gfriends","birthday":"1997-12-03T00:00:00Z","height":160,"cup_size":"D","images":["https://cdn.example/remu.jpg"]}}""", "application/json"),
                _ => throw new InvalidOperationException("Unexpected MetaTube actor request: " + path),
            };
        }));

        ActorProfileCandidate result = Assert.Single(await provider.SearchAsync("涼森れむ", [],
            new(true, 1, "http://192.168.10.21:5801/", 30, 0, "", true, true), CancellationToken.None));
        Assert.Equal("MetaTube", result.Source);
        Assert.Equal("1997-12-03", result.Profile.BirthDate);
        Assert.Equal(160, result.Profile.HeightCm);
        Assert.Equal("D", result.Profile.Cup);
        Assert.Equal("http://192.168.10.21:5801/v1/images/primary/Gfriends/%E6%B6%BC%E6%A3%AE%E3%82%8C%E3%82%80", result.Profile.AvatarUrl);
        Assert.Contains("https://cdn.example/remu.jpg", result.Profile.FallbackAvatarUrls ?? []);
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

    [Fact]
    public async Task MinnanoExtractsJapaneseCupWithoutWordBoundaryBugAndFallsBackToAliases()
    {
        var requests = new List<string>();
        var provider = new MinnanoActorProfileProvider(Factory(request => {
            string path = request.RequestUri!.PathAndQuery;
            requests.Add(path);
            if (path.Contains("search_word=PrimaryOnly", StringComparison.Ordinal))
                return Ok("<html><body>No match</body></html>");
            if (path.Contains("search_word=AliasName", StringComparison.Ordinal))
                return Ok("""<a href="/actress/profile/777">AliasName</a>""");
            if (path == "/actress/profile/777")
                return Ok("""<table><tr><th>カップ</th><td>Dカップ</td></tr></table>""");
            throw new InvalidOperationException("Unexpected Minnano request: " + path);
        }));

        IReadOnlyList<ActorProfileCandidate> results = await provider.SearchAsync(
            "PrimaryOnly", ["AliasName"], SettingsDefaults.Minnano with { Enabled = true }, CancellationToken.None);

        ActorProfileCandidate only = Assert.Single(results);
        Assert.Equal("D", only.Profile.Cup);
        Assert.Contains(requests, r => r.Contains("PrimaryOnly", StringComparison.Ordinal));
        Assert.Contains(requests, r => r.Contains("AliasName", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AmaneActorProviderClearsStuckPendingTaskOn404AndResubmits()
    {
        int submitCount = 0;
        var provider = new AmaneActorProfileProvider(Factory(request => {
            string path = request.RequestUri!.PathAndQuery;
            if (path.StartsWith("/api/actors?search=", StringComparison.Ordinal))
                return Ok("""{"items":[{"id":25,"name":"架空花子","aliases":[]}],"total":1}""", "application/json");
            if (path == "/api/actors/25")
                return Ok("""{"id":25,"name":"架空花子","aliases":[],"image_urls":[],"source_urls":{}}""", "application/json");
            if (path == "/api/tasks/batch/submit") {
                submitCount++;
                return Ok(submitCount == 1
                    ? """{"submitted":1,"missing":0,"skipped":0,"task_ids":[101]}"""
                    : """{"submitted":1,"missing":0,"skipped":0,"task_ids":[102]}""", "application/json");
            }
            if (path == "/api/tasks/101")
                return new HttpResponseMessage(HttpStatusCode.NotFound);
            if (path == "/api/tasks/102")
                return Ok("""{"id":102,"type":"actor_scrape","status":"done","payload":{"actor_id":25},"result":{"type":"actor_scrape","field_sources":{},"outcomes":[{"site":"minnano","outcome":"success","reason":"ok"}]}}""", "application/json");
            throw new InvalidOperationException("Unexpected Amane actor path: " + path);
        }));

        await Assert.ThrowsAsync<HttpRequestException>(() => provider.SearchAsync(
            "架空花子", [], new(true, 1, "http://amane.test/", 35, 0, "token", true, true), CancellationToken.None));

        var recovered = await provider.SearchAsync(
            "架空花子", [], new(true, 1, "http://amane.test/", 35, 0, "token", true, true), CancellationToken.None);
        Assert.Single(recovered);
        Assert.Equal(2, submitCount);
    }

    [Fact]
    public async Task ProvidersExtractMeasurementsBloodTypeDebutDateAndSourceUrl()
    {
        var amane = new AmaneActorProfileProvider(Factory(request => request.RequestUri!.PathAndQuery switch {
            "/api/actors?search=%E6%96%B0%E4%BA%95&limit=100" => Ok("""{"items":[{"id":1,"name":"新井","aliases":[]}],"total":1}""", "application/json"),
            "/api/actors/1" => Ok("""{"id":1,"name":"新井","aliases":[],"birthday":"2000-10-03","height":157,"cup":"F","measurements":{"bust":85,"waist":56,"hip":86},"blood_type":"A","debut_date":"2021-06-10","image_urls":["/api/resources/a"],"source_urls":{"minnano":"https://www.minnano-av.com/actress1.html"}}""", "application/json"),
            _ => throw new InvalidOperationException(request.RequestUri.PathAndQuery),
        }));
        ActorProfileCandidate amaneRes = Assert.Single(await amane.SearchAsync("新井", [], new(true, 1, "http://amane.test/", 35, 0, "t", true, true), CancellationToken.None));
        Assert.Equal("B85 / W56 / H86", amaneRes.Profile.Measurements);
        Assert.Equal("A", amaneRes.Profile.BloodType);
        Assert.Equal("2021-06-10", amaneRes.Profile.DebutDate);
        Assert.Equal("https://www.minnano-av.com/actress1.html", amaneRes.Profile.SourceUrl);

        var metaTube = new MetaTubeActorProfileProvider(Factory(request => request.RequestUri!.PathAndQuery switch {
            "/v1/actors/search?q=%E6%96%B0%E4%BA%95&fallback=True" => Ok("""{"data":[{"id":"1","name":"新井","provider":"XSlist","images":["https://cdn.example/a.jpg"]}]}""", "application/json"),
            "/v1/actors/XSlist/1?lazy=True" => Ok("""{"data":{"id":"1","name":"新井","provider":"XSlist","homepage":"https://xslist.example/1","height":157,"cup_size":"F","measurements":"B85 W56 H86","blood_type":"B型","debut_date":"2021-06-01T00:00:00Z","images":["https://cdn.example/a.jpg"]}}""", "application/json"),
            _ => throw new InvalidOperationException(request.RequestUri.PathAndQuery),
        }));
        ActorProfileCandidate mtRes = Assert.Single(await metaTube.SearchAsync("新井", [], new(true, 1, "http://mt.test/", 30, 0, "", true, true), CancellationToken.None));
        Assert.Equal("B85 / W56 / H86", mtRes.Profile.Measurements);
        Assert.Equal("B", mtRes.Profile.BloodType);
        Assert.Equal("2021-06-01", mtRes.Profile.DebutDate);
        Assert.Equal("https://xslist.example/1", mtRes.Profile.SourceUrl);

        var minnano = new MinnanoActorProfileProvider(Factory(request => request.RequestUri!.AbsolutePath.Contains("search_result")
            ? Ok("""<a href="/actress/profile/99">新井</a>""")
            : Ok("""<div>生年月日：2000-10-03</div><div>スリーサイズ：B85(F) W56 H86</div><div>血液型：O型</div><div>デビュー：2021年6月</div>""")));
        ActorProfileCandidate mnRes = Assert.Single(await minnano.SearchAsync("新井", [], SettingsDefaults.Minnano with { Enabled = true }, CancellationToken.None));
        Assert.Equal("B85 / W56 / H86", mnRes.Profile.Measurements);
        Assert.Equal("F", mnRes.Profile.Cup);
        Assert.Equal("O", mnRes.Profile.BloodType);
        Assert.Equal("2021-06", mnRes.Profile.DebutDate);
        Assert.Equal("https://www.minnano-av.com/actress/profile/99", mnRes.Profile.SourceUrl);

        var wiki = new WikipediaJpActorProfileProvider(Factory(_ => Ok("""
            {"query":{"pages":[{"title":"新井","fullurl":"https://ja.wikipedia.org/wiki/%E6%96%B0%E4%BA%95","extract":"新井（2000年10月3日 - ）。2021年6月デビュー。身長 157 cm。スリーサイズ B85・W56・H86。血液型AB型。"}]}}
            """, "application/json")));
        ActorProfileCandidate wkRes = Assert.Single(await wiki.SearchAsync("新井", [], SettingsDefaults.WikipediaJp with { Enabled = true }, CancellationToken.None));
        Assert.Equal("B85 / W56 / H86", wkRes.Profile.Measurements);
        Assert.Equal("AB", wkRes.Profile.BloodType);
        Assert.Equal("2021-06", wkRes.Profile.DebutDate);
        Assert.Equal("https://ja.wikipedia.org/wiki/%E6%96%B0%E4%BA%95", wkRes.Profile.SourceUrl);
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
