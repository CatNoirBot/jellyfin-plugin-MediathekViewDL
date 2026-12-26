using Broadcasters.Api;
using Broadcasters.Api.Zdf;
using Jellyfin.Plugin.MediathekViewDL.Configuration;
using Jellyfin.Plugin.MediathekViewDL.Configuration.SubscriptionSettings;
using Jellyfin.Plugin.MediathekViewDL.Services.Media;
using Jellyfin.Plugin.MediathekViewDL.Services.Subscriptions;
using Jellyfin.Plugin.MediathekViewDL.Services.Subscriptions.Runs;
using Jellyfin.Plugin.MediathekViewDL.Services.Zdf;
using MediathekView.Api.External;
using MediathekView.Api.Models;
using MediathekView.Api.Models.Enums;
using MediathekView.Api.Models.ResourceItem;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using Moq;

namespace Jellyfin.Plugin.MediathekViewDL.Tests;

/// <summary>
/// The app of the ZDF names all versions of a programme but the one with sign language.
/// </summary>
public sealed class ZdfVersionFinderTests : IDisposable
{
    private const string Page = "https://www.zdf.de/video/serien/single-bells-104/bieke-100";
    private const string File = "261201_2255_sendung_sbc";
    private readonly ZdfClientTests.FakeZdf _zdf = new();
    private readonly ZdfClient _client;
    private readonly MemoryCache _cache = new(new MemoryCacheOptions());
    private readonly VideoParser _parser = new(Mock.Of<ILogger<VideoParser>>(), new LanguageDetectionService());
    private readonly ZdfVersionFinder _finder;
    private readonly Subscription _subscription = new() { Id = Guid.NewGuid(), Name = "Single Bells", Download = new DownloadSettings { SearchZdfVersions = true } };

    public ZdfVersionFinderTests()
    {
        _client = new ZdfClient(new HttpClient(_zdf), Mock.Of<ILogger<ZdfClient>>());
        _finder = new ZdfVersionFinder(_client, _parser, _cache, Mock.Of<ILogger<ZdfVersionFinder>>());
    }

    public void Dispose() => _cache.Dispose();

    [Theory]
    [InlineData("Bieke (S03/E04)", "_a1a2")]
    [InlineData("Bieke (S03/E04)(nld)", "_a3a4")]
    [InlineData("Bieke (S03/E04) (Audiodeskription)", "_a5a6")]
    [InlineData("Bieke (S03/E04) (Audiodeskription) (Hörfassung)", "_a5a6")]
    public async Task CompleteAsync_ShouldFindAllVersions_WhicheverIsListed(string title, string sound)
    {
        // Act
        var group = Assert.Single(await CompleteAsync(CreateEntry("listed", title, sound)));

        // Assert: MediathekView's files have twice as many pictures per second
        Assert.Equal(["deu", "deu ad", "nld"], group.Versions.Select(version => version.Language + (version.HasAudiodescription == true ? " ad" : string.Empty)).Order(StringComparer.Ordinal));
        Assert.All(group.Versions, version => Assert.Equal(("Bieke (S03/E04)", Page), (version.Title, version.WebsiteUrl)));
        Assert.All(group.Versions, version => Assert.Equal(["6660k_p37v17", "3360k_p36v17", "808k_p11v17"], version.VideoUrls.Select(video => string.Join('_', video.Url[..^4].Split('_')[^2..]))));
        Assert.EndsWith($"{sound}_6660k_p37v17.mp4", group.Versions.Single(version => version.Id == "listed").VideoUrls[0].Url, StringComparison.Ordinal);
        Assert.Null(group.SeasonNumber); // the title has it
    }

    [Fact]
    public async Task CompleteAsync_ShouldTakeTheSubtitlesOfTheZdf_AsThoseListedCanBeGone()
    {
        // Arrange
        var entry = CreateEntry("listed", "Bieke (S03/E04)", "_a1a2") with { SubtitleUrls = [new SubtitleUrlDto { Url = "https://utstreaming.zdf.de/mtt/old.vtt", Type = SubtitleType.WEBVTT }] };

        // Act
        var group = Assert.Single(await CompleteAsync(entry));

        // Assert: the language is only named next to the original
        Assert.All(group.Versions, version => Assert.EndsWith("_Single_Bells_304_Bieke_25fps_Nicolai_2026.vtt", Assert.Single(version.SubtitleUrls).Url, StringComparison.Ordinal));
        Assert.All(group.Versions, version => Assert.Equal(version.IsOriginal == true ? "deu" : null, version.SubtitleUrls[0].Language));
    }

    [Fact]
    public async Task CompleteAsync_ShouldKeepSignLanguage_WhichOnlyMediathekViewHas()
    {
        // Act
        var signed = CreateEntry("signed", "Bieke (S03/E04) (Gebärdensprache)", "_dgs");
        var both = Assert.Single(await CompleteAsync(signed, CreateEntry("normal", "Bieke (S03/E04)", "_a1a2")));
        var alone = Assert.Single(await CompleteAsync(signed));

        // Assert: its own format says nothing about the others
        Assert.Equal((4, 4), (both.Versions.Count, alone.Versions.Count));
        Assert.All(new[] { both, alone }, group => Assert.Equal(("signed", signed.VideoUrls), group.Versions.Where(version => version.HasSignLanguage == true).Select(version => (version.Id, version.VideoUrls)).Single()));
        Assert.EndsWith("_a1a2_6628k_p61v17.mp4", alone.Versions[0].VideoUrls[0].Url, StringComparison.Ordinal);
        Assert.Equal("Bieke (S03/E04)", alone.Versions[0].Title);
    }

    [Fact]
    public async Task CompleteAsync_ShouldLeaveAnEntryAlone_WithAnotherVideo()
    {
        // Arrange: a page of 3sat with the same name
        var entry = CreateEntry("other", "Bieke") with { WebsiteUrl = "https://www.3sat.de/kultur/bieke-100.html", VideoUrls = [new VideoUrlDto { Url = "https://example.org/kultur/260101_bieke_3360k_p36v17.mp4", Quality = 2 }] };

        // Act
        var group = Assert.Single(await CompleteAsync(entry));

        // Assert
        Assert.Same(entry, Assert.Single(group.Versions));
    }

    [Fact]
    public async Task CompleteAsync_ShouldOnlyReplaceTheRightVideo_OnAPageWithSeveral()
    {
        // Arrange: the page gets a new video each month. The first entry is an older one, with another format
        var older = CreateEntry("older", "Bestenliste für November") with { VideoUrls = [new VideoUrlDto { Url = "https://example.org/261101_liste_3328k_p36v13.mp4", Quality = 2 }] };
        var signed = CreateEntry("signed", "Bestenliste für Dezember (Gebärdensprache)") with { VideoUrls = [new VideoUrlDto { Url = "https://example.org/261201_kopie_3328k_p36v13.mp4", Quality = 2 }] };

        // Act
        var groups = await CompleteAsync(older, signed, CreateEntry("normal", "Bestenliste für Dezember", "_a1a2"));

        // Assert: a file of another name with sign language still belongs to it
        Assert.Equal(2, groups.Count);
        Assert.Same(older, Assert.Single(groups[0].Versions));
        Assert.Equal(["normal", "signed"], groups[1].Versions.Where(version => version.Id is "normal" or "signed").Select(version => version.Id));
        Assert.Equal(["normal"], groups[1].Versions.SelectMany(version => version.Replaces).Select(entry => entry.Id));
        Assert.All(groups[1].Versions, version => Assert.Equal("Bestenliste für Dezember", version.Title));
        Assert.EndsWith("_a1a2_3360k_p36v17.mp4", groups[1].Versions[0].VideoUrls[1].Url, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Bieke", 3, 4)]
    [InlineData("Bieke (S03/E04)", null, null)]
    [InlineData("Trailer: Bieke", null, null)]
    public async Task CompleteAsync_ShouldOnlyNumberAnEpisode_WhoseTitleDoesNot(string title, int? season, int? episode)
    {
        // Act
        var group = Assert.Single(await CompleteAsync(CreateEntry("listed", title, "_a1a2")));

        // Assert
        Assert.Equal((season, episode, season is null ? null : ResultGroupType.Episode), (group.SeasonNumber, group.EpisodeNumber, group.Type));
    }

    [Theory]
    [InlineData(true, "S03E04 - Bieke.mkv; S03E04 - Bieke.nld.mka")]
    [InlineData(false, "S03E04 - Bieke.mkv")]
    [InlineData(null, "S03E04 - Bieke.mkv")]
    public async Task Subscription_ShouldLoadTheOriginal_FromASingleEntry(bool? option, string expected)
    {
        // Arrange
        _subscription.Download = new DownloadSettings { SearchZdfVersions = option };

        // Act
        var jobs = await CreateProcessor(_client, CreateEntry("normal", "Bieke (S03/E04)", "_a1a2")).GetJobsForSubscriptionAsync(_subscription, false, CancellationToken.None);

        // Assert
        Assert.Equal(expected.Split("; "), jobs.SelectMany(job => job.DownloadItems).Select(item => Path.GetFileName(item.DestinationPath)));
    }

    [Theory]
    [InlineData("12", "Eine Sendung ab 12 übersprungen, das ZDF gibt sie nur von 20 bis 6 Uhr frei.")]
    [InlineData("16", "Eine Sendung ab 16 übersprungen, das ZDF gibt sie nur von 22 bis 6 Uhr frei.")]
    [InlineData("18", "Eine Sendung ab 18 übersprungen, das ZDF gibt sie nur von 23 bis 6 Uhr frei.")]
    [InlineData("12,16", "2 Sendungen ab 12 übersprungen, das ZDF gibt sie nur von 22 bis 6 Uhr frei.")]
    public async Task Run_ShouldTellWhenAProgrammeIsShown(string ages, string expected)
    {
        // Arrange
        var client = new Mock<IZdfClient>();
        var entries = ages.Split(',').Select(age =>
        {
            client.Setup(x => x.GetProgrammeAsync($"ab-{age}", It.IsAny<CancellationToken>())).ThrowsAsync(new AgeRestrictionException(int.Parse(age)));
            return CreateEntry(age, $"Folge {age}", "_a1a2") with { WebsiteUrl = $"https://www.zdf.de/video/ab-{age}" };
        }).ToArray();
        var run = new SubscriptionRun(_subscription.Id, _subscription.Name);

        // Act
        await CreateProcessor(client.Object, entries).ProcessSubscriptionAsync(_subscription, run, CancellationToken.None);

        // Assert
        Assert.StartsWith(expected, run.ErrorMessage, StringComparison.Ordinal);
        Assert.All(run.GetLog(), entry => Assert.Equal(RunOutcome.Waiting, entry.Outcome));
    }

    private static ResultItemDto CreateEntry(string id, string title, string sound = "") => new()
    {
        Id = id,
        Channel = "ZDFneo",
        Topic = "Single Bells",
        Title = title,
        Description = "Aus MediathekView",
        Timestamp = new DateTimeOffset(2026, 12, 1, 22, 55, 0, TimeSpan.Zero),
        Duration = TimeSpan.FromMinutes(25),
        WebsiteUrl = Page,
        VideoUrls = new[] { "6660k_p37v17", "3360k_p36v17", "808k_p11v17" }.Select((format, index) => new VideoUrlDto { Url = $"https://nrodlzdf-a.akamaihd.net/dach/zdf/26/12/{File}/4/{File}{sound}_{format}.mp4", Quality = 3 - index }).ToList(),
        SubtitleUrls = [],
        ExternalIds = [],
    };

    private Task<IReadOnlyList<ResultGroupDto>> CompleteAsync(params ResultItemDto[] entries) =>
        _finder.CompleteAsync(entries.Select(ResultGroupDto.FromSingleVersion).ToList(), keepUnanswered: false, CancellationToken.None);

    private SubscriptionProcessor CreateProcessor(IZdfClient client, params ResultItemDto[] entries)
    {
        var search = new Mock<IMediathekViewApiClient>();
        search
            .Setup(x => x.SearchAsync(It.IsAny<ApiQueryDto>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new QueryResultDto { QueryInfo = new QueryInfoDto { TotalResults = entries.Length }, Groups = entries.Select(ResultGroupDto.FromSingleVersion).ToList() });
        var configuration = new PluginConfiguration { Paths = { DefaultSubscriptionShowPath = "/serien", DefaultSubscriptionMoviePath = "/filme" } };
        return SubscriptionProcessorFactory.Create(
            search.Object,
            _parser,
            Mock.Of<IConfigurationProvider>(provider => provider.Configuration == configuration && provider.ConfigurationOrNull == configuration),
            zdfClient: client);
    }
}
