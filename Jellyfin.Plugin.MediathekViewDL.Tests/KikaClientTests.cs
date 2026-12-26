using System.Net;
using Broadcasters.Api;
using Broadcasters.Api.Kika;
using Microsoft.Extensions.Logging;
using Moq;

namespace Jellyfin.Plugin.MediathekViewDL.Tests;

/// <summary>
/// Reads real answers of KiKA, shortened to what the plugin looks at. See <c>TestData/Kika</c>.
/// </summary>
public class KikaClientTests
{
    private const string Series = "tiere-bis-unters-dach-100";
    private readonly FakeKika _kika = new();
    private readonly KikaClient _client;

    public KikaClientTests() => _client = new KikaClient(new HttpClient(_kika), Mock.Of<ILogger<KikaClient>>());

    [Fact]
    public async Task GetEpisodeAsync_ShouldReadSeasonNumberAndReference()
    {
        // Act
        var episode = await _client.GetEpisodeAsync("boeller-alarm-102", CancellationToken.None);

        // Assert
        Assert.Equal(new KikaEpisode("149. Böller-Alarm", Series, 12, 149, new KikaReference("Y3JpZDovL3N3ci5kZS9hZXgvbzIzNjMxMTI")), episode);
    }

    [Fact]
    public async Task GetSeasonsAsync_ShouldReadAllPages()
    {
        // Act
        var series = await _client.GetSeasonsAsync(Series, [11, 12], CancellationToken.None);

        // Assert
        var episodes = series!.Episodes;
        Assert.Equal("Tiere bis unters Dach", series.Title);
        Assert.Equal(Enumerable.Range(131, 19), episodes.Select(episode => episode.Number!.Value).Order());
        Assert.Equal((11, 12), (episodes.Single(episode => episode.Number == 143).Season, episodes.Single(episode => episode.Number == 144).Season));
        Assert.Equal(4, _kika.Requests.Count); // the series, two pages and one
    }

    [Theory]
    [InlineData("videos/")]
    [InlineData("brands/")]
    [InlineData("page=1")]
    public async Task ShouldTellNoAnswer_FromNothing(string failing)
    {
        // Arrange
        _kika.Failing = failing;
        async Task<(bool, bool)> AskAsync(HttpStatusCode code, string content)
        {
            _kika.Failure = () => new HttpResponseMessage(code) { Content = new StringContent(content) };
            return (await _client.GetEpisodeAsync("boeller-alarm-102", CancellationToken.None) is not null, await _client.GetSeasonsAsync(Series, [11, 12], CancellationToken.None) is not null);
        }

        // Act
        var (gone, broken, noJson) = (await AskAsync(HttpStatusCode.NotFound, string.Empty), await AskAsync(HttpStatusCode.BadGateway, string.Empty), await AskAsync(HttpStatusCode.OK, "<html>"));

        // Assert: half a season is no answer
        var isVideo = failing == "videos/";
        Assert.Equal(((true, true), (!isVideo, isVideo), (!isVideo, isVideo)), (gone, broken, noJson));
    }

    [Fact]
    public async Task GetEpisodeAsync_ShouldTell_WhenItAskedTooOften()
    {
        // Arrange
        _kika.Failure = () => new HttpResponseMessage(HttpStatusCode.TooManyRequests) { Content = new StringContent(string.Empty) };

        // Act / Assert
        await Assert.ThrowsAsync<BroadcasterBusyException>(() => _client.GetEpisodeAsync("boeller-alarm-102", CancellationToken.None));
    }

    [Theory]
    [InlineData("ard-Y3JpZDovL3N3ci5kZS8xNzYyMDIwMg", "Y3JpZDovL3N3ci5kZS8xNzYyMDIwMg")]
    [InlineData("ard-Y3JpZDovL25kci5kZS80NDI2XzIwMjItMTItMjUtMDgtMjA-dgs", "Y3JpZDovL25kci5kZS80NDI2XzIwMjItMTItMjUtMDgtMjA")]
    [InlineData("zdf-SCMS_de328360-7edb-4e89-9543-bb8a584054a6-ad", "zdf")]
    [InlineData("VOID0780ea7c-1000-467a-a4d4-75f61e7512c0", null)]
    [InlineData(null, null)]
    public void Parse_ShouldTellWhereAVideoComesFrom(string? externalId, string? expected)
    {
        // Act
        var reference = KikaReference.Parse(externalId);

        // Assert
        Assert.Equal(expected, reference is null ? null : reference.ArdProgramme ?? "zdf");
    }

    [Theory]
    [InlineData("https://www.kika.de/tiere-bis-unters-dach/videos/boeller-alarm-102", "boeller-alarm-102")]
    [InlineData("https://www.kika.de/filme/videos/audiodeskription/weihnachten-in-sommerby-als-hoerfilm-100/", "weihnachten-in-sommerby-als-hoerfilm-100")]
    [InlineData("https://www.kika.de/tiere-bis-unters-dach/index.html", null)]
    [InlineData("https://www.ardmediathek.de/video/Y3JpZDovL3N3ci5kZS8xNzYyMDIwMg", null)]
    [InlineData("https://notkika.de/a/videos/b", null)]
    [InlineData(null, null)]
    public void GetVideo_ShouldReadTheId(string? url, string? expected)
    {
        // Act / Assert
        Assert.Equal(expected, KikaPageUrl.GetVideo(url));
    }

    /// <summary>
    /// Answers with the files in <c>TestData/Kika</c>, or that there is no such page.
    /// </summary>
    private sealed class FakeKika : HttpMessageHandler
    {
        public string Failing { get; set; } = string.Empty;

        public Func<HttpResponseMessage>? Failure { get; set; }

        public List<string> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.PathAndQuery;
            Requests.Add(path);
            if (Failure is not null && path.Contains(Failing == "videos/" ? "/v1/videos/" : Failing, StringComparison.Ordinal))
            {
                return Failure();
            }

            const string List = "/_next-api/proxy/v1/videosubchannels/alle-folgen-652/videos?page=";
            const string Kind = "&videoType=mainContent&platform=kikade";
            var file = path switch
            {
                "/_next-api/proxy/v1/videos/boeller-alarm-102" => "episode-149.json",
                "/_next-api/proxy/v1/brands/" + Series => "brand.json",
                List + "0&season=11" + Kind => "season-11-page-0.json",
                List + "1&season=11" + Kind => "season-11-page-1.json",
                List + "0&season=12" + Kind => "season-12-page-0.json",
                _ => null,
            };
            return file is null
                ? new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent(string.Empty) }
                : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "TestData", "Kika", file), cancellationToken)) };
        }
    }
}
