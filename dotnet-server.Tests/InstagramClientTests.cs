using System.Net;
using System.Text;
using dotnet_server._Integrations;
using Microsoft.Extensions.Options;
using Xunit;

public class InstagramClientTests
{
    [Fact]
    public void SyncStaysOffUntilTheFlagIsSet()
    {
        Assert.False(new InstagramOptions().SyncEnabled);
    }

    [Fact]
    public async Task MapsImagesReelsAndCarouselChildrenWithoutExposingTokenInUrl()
    {
        var handler = new Handler("""
        {"data":[
          {"id":"photo","media_type":"IMAGE","like_count":2241,"media_url":"https://cdn.example/photo.jpg","caption":"Healed tattoo","alt_text":"May be an image of one person","permalink":"https://www.instagram.com/p/photo/","timestamp":"2026-10-01T12:00:00+0000"},
          {"id":"reel","media_type":"VIDEO","media_product_type":"REELS","media_url":"https://cdn.example/reel.mp4","thumbnail_url":"https://cdn.example/reel.jpg","timestamp":"2026-10-02T12:00:00+0000"},
          {"id":"album","media_type":"CAROUSEL_ALBUM","caption":"Two pieces","permalink":"https://www.instagram.com/p/album/","timestamp":"2026-10-03T12:00:00+0000","children":{"data":[
            {"id":"child1","media_type":"IMAGE","media_url":"https://cdn.example/1.jpg"},
            {"id":"child2","media_type":"VIDEO","media_url":"https://cdn.example/2.mp4","thumbnail_url":"https://cdn.example/2.jpg"}]}}
        ]}
        """);
        var items = await Client(handler).FetchAsync(default);
        Assert.Equal(3, items.Count);
        Assert.Equal("Healed tattoo", items[0].Caption);
        Assert.Equal(2241, items[0].LikeCount);
        Assert.True(items[0].IsPortrait);
        Assert.False(items[1].IsPortrait);
        Assert.Equal("VIDEO", items[1].MediaType);
        Assert.True(items[1].IsReel);
        Assert.Equal("https://cdn.example/reel.jpg", items[1].ThumbnailUrl);
        Assert.Equal("album", items[2].Id);
        Assert.Equal("CAROUSEL_ALBUM", items[2].MediaType);
        Assert.Equal("https://cdn.example/1.jpg", items[2].MediaUrl);
        Assert.Equal("Two pieces", items[2].Caption);
        Assert.False(items[2].IsReel);
        Assert.Equal("https://www.instagram.com/p/album/", items[2].Permalink);
        Assert.DoesNotContain("private-test-token", handler.Paths.Single());
        Assert.Equal("Bearer private-test-token", handler.Auth.Single());
    }

    [Fact]
    public async Task ViewInsightsParseTheTotalAndADenialDoesNotEchoTheToken()
    {
        var ok = new Handler("""{"data":[{"name":"views","total_value":{"value":19400}}]}""");
        var parsed = await Client(ok).TryGetViewsAsync("private-test-token", "17841436337009044", default);
        Assert.False(parsed.Denied);
        Assert.Equal(19400, parsed.Value);
        Assert.Contains("/insights?metric=views", ok.Paths.Single());
        Assert.DoesNotContain("private-test-token", ok.Paths.Single());

        const string secret = "page-token-secret";
        var denied = new Handler("{\"error\":{\"message\":\"" + secret + "\",\"code\":10}}") { Status = HttpStatusCode.Forbidden };
        var blocked = await FacebookClient(denied, secret).TryGetViewsAsync(secret, "17841436337009044", default);
        Assert.True(blocked.Denied);
        Assert.Null(blocked.Value);
    }

    [Fact]
    public async Task PaginatesUsingTrustedHostAndEncodedCursor()
    {
        var handler = new Handler("""{"data":[],"paging":{"next":"https://untrusted.example/?access_token=secret","cursors":{"after":"a+b/="}}}""", """{"data":[]}""");
        await Client(handler).FetchAsync(default);
        Assert.Equal(2, handler.Paths.Count);
        Assert.All(handler.Hosts, host => Assert.Equal("graph.instagram.com", host));
        Assert.Contains("after=a%2Bb%2F%3D", handler.Paths[1]);
    }

    [Fact]
    public async Task ReelWithOnlyAThumbnailIsKeptAndRankedByLikes()
    {
        var handler = new Handler("""
        {"data":[
          {"id":"boosted","media_type":"VIDEO","media_product_type":"REELS","like_count":1501,"thumbnail_url":"https://cdn.example/boosted.jpg","caption":"Jaguar headdress","permalink":"https://www.instagram.com/reel/boosted/","timestamp":"2026-12-06T12:00:00+0000"},
          {"id":"blank","media_type":"VIDEO","media_product_type":"REELS","like_count":9,"timestamp":"2026-12-06T11:00:00+0000"}
        ]}
        """);
        var items = await Client(handler).FetchAsync(default);
        var reel = Assert.Single(items);
        Assert.Equal("boosted", reel.Id);
        Assert.Equal("VIDEO", reel.MediaType);
        Assert.True(reel.IsReel);
        Assert.Equal(1501, reel.LikeCount);
        Assert.Equal("https://cdn.example/boosted.jpg", reel.ThumbnailUrl);
        Assert.Equal("https://cdn.example/boosted.jpg", reel.MediaUrl);
    }

    [Fact]
    public async Task RejectsNonHttpsMedia()
    {
        var handler = new Handler("""{"data":[{"id":"bad","media_type":"IMAGE","media_url":"javascript:alert(1)","timestamp":"2026-10-01T12:00:00Z"}]}""");
        Assert.Empty(await Client(handler).FetchAsync(default));
    }

    [Fact]
    public async Task UpstreamErrorsDoNotIncludeResponseBodyOrCredentials()
    {
        var handler = new Handler("private-test-token") { Status = HttpStatusCode.Unauthorized };
        var error = await Assert.ThrowsAsync<InstagramGraphException>(() => Client(handler).FetchAsync(default));
        Assert.Contains("401", error.Message);
        Assert.DoesNotContain("private-test-token", error.ToString());
    }

    [Fact]
    public async Task RefreshEscapesTheTokenAndOmitsItFromErrors()
    {
        const string secret = "secret+token/&=";
        var handler = new Handler("""{"access_token":"refreshed-token","token_type":"bearer","expires_in":5183944}""");
        var refreshed = await Client(handler).RefreshAsync(secret, default);
        Assert.Equal("refreshed-token", refreshed.AccessToken);
        Assert.Equal(5183944, refreshed.ExpiresIn);
        Assert.Equal("graph.instagram.com", handler.Hosts.Single());
        Assert.Contains("grant_type=ig_refresh_token", handler.Paths.Single());
        Assert.Contains("access_token=secret%2Btoken%2F%26%3D", handler.Paths.Single());
        Assert.DoesNotContain(secret, handler.Paths.Single());
        Assert.Equal("", handler.Auth.Single());

        var failed = new Handler(secret) { Status = HttpStatusCode.BadRequest };
        var error = await Assert.ThrowsAsync<InstagramGraphException>(() => Client(failed).RefreshAsync(secret, default));
        Assert.Contains("400", error.Message);
        Assert.DoesNotContain(secret, error.ToString());
    }

    [Fact]
    public async Task IncompleteRefreshDoesNotEchoTheResponse()
    {
        var handler = new Handler("""{"access_token":"partial-token"}""");
        var error = await Assert.ThrowsAsync<HttpRequestException>(() => Client(handler).RefreshAsync("seed-token", default));
        Assert.Equal("Instagram token refresh returned an incomplete response.", error.Message);
        Assert.DoesNotContain("partial-token", error.ToString());
    }

    [Fact]
    public async Task FacebookLoginReadsTheBusinessAccountOnGraphFacebook()
    {
        const string pageToken = "page-access-token";
        var handler = new Handler("""
        {"data":[
          {"id":"photo","media_type":"IMAGE","media_url":"https://cdn.example/photo.jpg","permalink":"https://www.instagram.com/p/photo/","timestamp":"2026-10-01T12:00:00+0000"},
          {"id":"album","media_type":"CAROUSEL_ALBUM","permalink":"https://www.instagram.com/p/album/","timestamp":"2026-10-02T12:00:00+0000","children":{"data":[
            {"id":"child","media_type":"IMAGE","media_url":"https://cdn.example/child.jpg"}]}}
        ]}
        """);
        var items = await FacebookClient(handler, pageToken).FetchAsync(default);
        Assert.Equal(2, items.Count);
        Assert.Equal("album", items[1].Id);
        Assert.Equal("CAROUSEL_ALBUM", items[1].MediaType);
        Assert.Equal("https://cdn.example/child.jpg", items[1].MediaUrl);
        Assert.Equal("https://www.instagram.com/p/album/", items[1].Permalink);
        Assert.Equal("graph.facebook.com", handler.Hosts.Single());
        Assert.StartsWith("/v27.0/17841436337009044/media?", handler.Paths.Single());
        Assert.Contains("children{id,media_type,media_url,thumbnail_url}", Uri.UnescapeDataString(handler.Paths.Single()));
        Assert.DoesNotContain(pageToken, handler.Paths.Single());
        Assert.Equal("Bearer " + pageToken, handler.Auth.Single());
    }

    [Fact]
    public async Task UserIdSelectsFacebookLoginWhenProviderIsUnset()
    {
        var handler = new Handler("""{"data":[]}""");
        var client = new InstagramClient(new HttpClient(handler), Options.Create(new InstagramOptions
        {
            AccessToken = "page-access-token",
            UserId = "17841436337009044"
        }));
        Assert.Empty(await client.FetchAsync(default));
        Assert.Equal("graph.facebook.com", handler.Hosts.Single());
    }

    [Fact]
    public async Task InstagramProviderStaysOnGraphInstagramWhenUserIdIsAlsoSet()
    {
        var handler = new Handler("""{"data":[]}""");
        var client = new InstagramClient(new HttpClient(handler) { BaseAddress = new Uri("https://graph.instagram.com/") }, Options.Create(new InstagramOptions
        {
            AccessToken = "ig-token",
            Provider = "instagram",
            UserId = "17841436337009044"
        }));
        Assert.Empty(await client.FetchAsync(default));
        Assert.Equal("graph.instagram.com", handler.Hosts.Single());
        Assert.Contains("/me/media?", handler.Paths.Single());
    }

    [Fact]
    public async Task FacebookModeRejectsAMissingUserIdWithoutARequest()
    {
        var handler = new Handler();
        var client = FacebookClient(handler, "page-access-token", userId: "");
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => client.FetchAsync(default));
        Assert.Contains("Instagram__UserId", error.Message);
        Assert.Empty(handler.Paths);
    }

    [Fact]
    public async Task InvalidPageTokenRecordsGraphCodeWithoutTheResponseBody()
    {
        const string secret = "page-token-secret";
        var handler = new Handler("{\"error\":{\"message\":\"" + secret + "\",\"code\":190}}") { Status = HttpStatusCode.BadRequest };
        var error = await Assert.ThrowsAsync<InstagramGraphException>(() => FacebookClient(handler, secret).FetchAsync(default));
        Assert.Equal(HttpStatusCode.BadRequest, error.StatusCode);
        Assert.Equal(190, error.GraphCode);
        Assert.True(error.TokenRejected);
        Assert.DoesNotContain(secret, error.ToString());
    }

    [Fact]
    public async Task MissingTokenMakesNoNetworkRequest()
    {
        var handler = new Handler();
        var client = new InstagramClient(new HttpClient(handler), Options.Create(new InstagramOptions()));
        await Assert.ThrowsAsync<InvalidOperationException>(() => client.FetchAsync(default));
        Assert.Empty(handler.Paths);
    }

    private static InstagramClient Client(Handler handler) => new(new HttpClient(handler) { BaseAddress = new Uri("https://graph.instagram.com/") },
        Options.Create(new InstagramOptions { AccessToken = "private-test-token" }));

    private static InstagramClient FacebookClient(Handler handler, string token, string userId = "17841436337009044") => new(new HttpClient(handler),
        Options.Create(new InstagramOptions
        {
            AccessToken = token,
            Provider = "facebook",
            UserId = userId,
            ApiVersion = InstagramOptions.CurrentApiVersion
        }));

    private class Handler(params string[] replies) : HttpMessageHandler
    {
        public List<string> Paths { get; } = [];
        public List<string> Hosts { get; } = [];
        public List<string> Auth { get; } = [];
        public HttpStatusCode Status { get; init; } = HttpStatusCode.OK;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Paths.Add(request.RequestUri!.PathAndQuery);
            Hosts.Add(request.RequestUri.Host);
            Auth.Add(request.Headers.Authorization?.ToString() ?? "");
            return Task.FromResult(new HttpResponseMessage(Status) { Content = new StringContent(replies[Paths.Count - 1], Encoding.UTF8, "application/json") });
        }
    }
}
