using System;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using DLsiteMetadata.Enums;
using DLsiteMetadata.Exceptions;
using DLsiteMetadata.Proxy;
using DLsiteMetadata.Tests.TestSupport;
using Newtonsoft.Json.Linq;
using Xunit;

namespace DLsiteMetadata.Tests;

public class VpnGateFallbackTests
{
    [Fact]
    public void PatchConfigJson_sets_japan_filter_and_disables_direct_fallback()
    {
        const string input = """
                             {
                               "sourceUrl": "http://www.vpngate.net/api/iphone/",
                               "refreshInterval": "30m",
                               "filterExpression": "true",
                               "selectionMode": "score",
                               "fallbackToDirect": true,
                               "socks5": {
                                 "listenAddress": "127.0.0.1:1080",
                                 "username": "",
                                 "password": ""
                               },
                               "web": {
                                 "listenAddress": "127.0.0.1:8080"
                               }
                             }
                             """;

        var patched = VpnGateProxyManager.PatchConfigJson(input, 12345, 23456);
        var json = JObject.Parse(patched);

        Assert.Equal("https://www.vpngate.net/api/iphone/", (string)json["sourceUrl"]);
        Assert.Equal("node.countryShort === \"JP\" && node.pingMs > 0", (string)json["filterExpression"]);
        Assert.False((bool)json["fallbackToDirect"]);
        Assert.Equal("speed", (string)json["selectionMode"]);
        Assert.Equal("8s", (string)json["connectTimeout"]);
        Assert.Equal("softether_https", (string)json["protocolPriority"][0]);
        Assert.Equal("127.0.0.1:12345", (string)json["socks5"]["listenAddress"]);
        Assert.Equal("127.0.0.1:23456", (string)json["web"]["listenAddress"]);
    }

    [Fact]
    public async Task ScrapGamePage_does_not_use_fallback_when_setting_is_disabled()
    {
        var primaryHandler = new StubHttpHandler().Respond(HttpStatusCode.OK, Fixture.Text("api_hidden_by_country.json"));
        var fallbackCalled = false;

        var settings = new DLsiteMetadataSettings { EnableJapaneseVpnFallback = false };
        var scrapper = new DLsiteScrapper(
            new NullLogger(),
            settings,
            () =>
            {
                fallbackCalled = true;
                return Task.FromResult<IWebProxy>(new WebProxy("127.0.0.1", 1080));
            },
            _ => new DLsiteProductApi(new NullLogger(), primaryHandler.CreateClient()));

        var ex = await Assert.ThrowsAsync<ProductUnavailableException>(() =>
            scrapper.ScrapGamePage("https://www.dlsite.com/maniax/work/=/product_id/RJ01099639.html", SupportedLanguages.en_US));

        Assert.True(ex.IsHiddenByCountry);
        Assert.False(fallbackCalled);
    }

    [Fact]
    public async Task ScrapGamePage_does_not_use_fallback_for_404_not_found()
    {
        var primaryHandler = new StubHttpHandler().Respond(HttpStatusCode.OK, Fixture.Text("api_not_found.json"));
        var fallbackCalled = false;

        var settings = new DLsiteMetadataSettings { EnableJapaneseVpnFallback = true };
        var scrapper = new DLsiteScrapper(
            new NullLogger(),
            settings,
            () =>
            {
                fallbackCalled = true;
                return Task.FromResult<IWebProxy>(new WebProxy("127.0.0.1", 1080));
            },
            _ => new DLsiteProductApi(new NullLogger(), primaryHandler.CreateClient()));

        var ex = await Assert.ThrowsAsync<ProductUnavailableException>(() =>
            scrapper.ScrapGamePage("https://www.dlsite.com/maniax/work/=/product_id/RJ99999999.html", SupportedLanguages.en_US));

        Assert.False(ex.IsHiddenByCountry);
        Assert.False(fallbackCalled);
    }

    [Fact]
    public async Task ScrapGamePage_retries_with_fallback_proxy_when_hidden_by_country_and_enabled()
    {
        var primaryHandler = new StubHttpHandler().Respond(HttpStatusCode.OK, Fixture.Text("api_hidden_by_country.json"));
        var fallbackHandler = new StubHttpHandler().Respond(HttpStatusCode.OK, Fixture.Text("api_cg_en.json"));
        var stubProxy = new WebProxy("127.0.0.1", 19080);

        var settings = new DLsiteMetadataSettings { EnableJapaneseVpnFallback = true };
        var scrapper = new DLsiteScrapper(
            new NullLogger(),
            settings,
            () => Task.FromResult<IWebProxy>(stubProxy),
            proxy => proxy == null
                ? new DLsiteProductApi(new NullLogger(), primaryHandler.CreateClient())
                : new DLsiteProductApi(new NullLogger(), fallbackHandler.CreateClient()));

        var result = await scrapper.ScrapGamePage(
            "https://www.dlsite.com/maniax/work/=/product_id/RJ01034407.html",
            SupportedLanguages.en_US);

        Assert.NotNull(result);
        Assert.False(string.IsNullOrWhiteSpace(result.Title));
        Assert.Single(primaryHandler.Requests);
        Assert.Single(fallbackHandler.Requests);
    }

    [Fact]
    public async Task ScrapGamePage_retries_transient_fallback_failures_until_tunnel_is_ready()
    {
        var primaryHandler = new StubHttpHandler().Respond(HttpStatusCode.OK, Fixture.Text("api_hidden_by_country.json"));
        var fallbackHandler = new StubHttpHandler()
            .Throw(new HttpRequestException("SOCKS5 tunnel not ready"))
            .Throw(new HttpRequestException("SOCKS5 tunnel not ready"))
            .Throw(new HttpRequestException("SOCKS5 tunnel not ready"))
            .Throw(new HttpRequestException("SOCKS5 tunnel not ready"))
            .Respond(HttpStatusCode.OK, Fixture.Text("api_cg_en.json"));
        var stubProxy = new WebProxy("127.0.0.1", 19080);

        var settings = new DLsiteMetadataSettings { EnableJapaneseVpnFallback = true };
        var scrapper = new DLsiteScrapper(
            new NullLogger(),
            settings,
            () => Task.FromResult<IWebProxy>(stubProxy),
            proxy => proxy == null
                ? new DLsiteProductApi(new NullLogger(), primaryHandler.CreateClient())
                : new DLsiteProductApi(new NullLogger(), fallbackHandler.CreateClient()),
            fallbackRetryTimeout: TimeSpan.FromSeconds(5),
            fallbackRetryDelay: TimeSpan.FromMilliseconds(10));

        var result = await scrapper.ScrapGamePage(
            "https://www.dlsite.com/maniax/work/=/product_id/RJ01034407.html",
            SupportedLanguages.en_US);

        Assert.NotNull(result);
        Assert.False(string.IsNullOrWhiteSpace(result.Title));
        Assert.Equal(5, fallbackHandler.Requests.Count);
    }

    [Fact]
    public async Task ScrapGamePage_does_not_retry_fallback_when_product_is_not_found()
    {
        var primaryHandler = new StubHttpHandler().Respond(HttpStatusCode.OK, Fixture.Text("api_hidden_by_country.json"));
        var fallbackHandler = new StubHttpHandler().Respond(HttpStatusCode.OK, Fixture.Text("api_not_found.json"));
        var stubProxy = new WebProxy("127.0.0.1", 19080);

        var settings = new DLsiteMetadataSettings { EnableJapaneseVpnFallback = true };
        var scrapper = new DLsiteScrapper(
            new NullLogger(),
            settings,
            () => Task.FromResult<IWebProxy>(stubProxy),
            proxy => proxy == null
                ? new DLsiteProductApi(new NullLogger(), primaryHandler.CreateClient())
                : new DLsiteProductApi(new NullLogger(), fallbackHandler.CreateClient()),
            fallbackRetryTimeout: TimeSpan.FromSeconds(5),
            fallbackRetryDelay: TimeSpan.FromMilliseconds(10));

        var ex = await Assert.ThrowsAsync<ProductUnavailableException>(() =>
            scrapper.ScrapGamePage(
                "https://www.dlsite.com/maniax/work/=/product_id/RJ99999999.html",
                SupportedLanguages.en_US));

        Assert.False(ex.IsHiddenByCountry);
        Assert.Single(fallbackHandler.Requests);
    }
}
