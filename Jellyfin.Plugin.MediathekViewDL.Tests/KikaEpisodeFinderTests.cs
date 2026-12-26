using Broadcasters.Api;
using Broadcasters.Api.Ard;
using Broadcasters.Api.Kika;
using Jellyfin.Plugin.MediathekViewDL.Configuration;
using Jellyfin.Plugin.MediathekViewDL.Configuration.SubscriptionSettings;
using Jellyfin.Plugin.MediathekViewDL.Services.Kika;
using Jellyfin.Plugin.MediathekViewDL.Services.Media;
using MediathekView.Api.Exceptions;
using MediathekView.Api.External;
using MediathekView.Api.Models;
using MediathekView.Api.Models.Enums;
using MediathekView.Api.Models.ResourceItem;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using Moq;

namespace Jellyfin.Plugin.MediathekViewDL.Tests;

/// <summary>
/// KiKA counts the episodes of most series through all seasons.
/// </summary>
public sealed class KikaEpisodeFinderTests : IDisposable
{
    private const string Series = "tiere-bis-unters-dach-100";
    private const string Alarm = "149. Böller-Alarm";
    private readonly MemoryCache _cache = new(new MemoryCacheOptions());
    private readonly VideoParser _parser = new(Mock.Of<ILogger<VideoParser>>(), new LanguageDetectionService());
    private readonly Mock<IKikaClient> _kikaMock = new();
    private readonly Mock<IArdClient> _ardMock = new();
    private readonly Mock<IMediathekViewApiClient> _apiMock = new();
    private readonly List<KikaEpisode> _listed = [];
    private readonly KikaEpisodeFinder _finder;

    public KikaEpisodeFinderTests()
    {
        _kikaMock.Setup(x => x.GetSeasonsAsync(Series, It.IsAny<IReadOnlyCollection<int>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string _, IReadOnlyCollection<int> seasons, CancellationToken _) => new KikaSeries("Tiere bis unters Dach", _listed.Where(episode => seasons.Contains(episode.Season!.Value)).ToList()));
        _ardMock.Setup(x => x.GetProgrammeAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(BroadcasterProgramme.NotFound);
        SetUpSearch();
        _finder = CreateFinder();
    }

    public void Dispose() => _cache.Dispose();

    [Theory]
    [InlineData(12, 149, "144-149", "131-143", 6)] // the last one before and the first one are both there
    [InlineData(12, 149, "144,149", "143", 6)] // what is missing elsewhere does not matter
    [InlineData(2, 14, "14-20", "1-13", 1)]
    [InlineData(1, 7, "", "", 7)] // nothing before it
    [InlineData(4, 7, "1-12", "1-20", 7)] // counts within the season
    [InlineData(12, 149, "145-149", "131-143", null)] // 144 could belong to either
    [InlineData(12, 149, "144-149", "131-142", null)]
    [InlineData(12, 149, "144-149", "", null)] // the whole season before is gone
    [InlineData(12, 149, "", "", null)]
    [InlineData(12, 149, "140-149", "131-143", null)] // they overlap
    [InlineData(4, 12, "11-12", "1-10", null)] // the first ones can be gone, as season 3 counts from 1
    public async Task CompleteAsync_ShouldOnlyConvertTheNumber_WhenNothingCanBeMissing(int season, int number, string listed, string before, int? expected)
    {
        // Arrange
        SetUpEpisode("alarm", Alarm, season, number);
        List(season, listed);
        List(season - 1, before);

        // Act
        var group = await CompleteAsync();

        // Assert
        Assert.Equal((expected is null ? null : season, expected), (group.SeasonNumber, group.EpisodeNumber));
        Assert.Equal(expected is null ? null : ResultGroupType.Episode, group.Type);
        _ardMock.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData("Böller-Alarm (S12/E06)", 6)]
    [InlineData("Böller-Alarm (S12/E149)", null)] // counts through all seasons itself
    [InlineData("Böller-Alarm (S12/E10)", null)] // then 140 would be in season 12, but it is in season 11
    [InlineData("Böller-Alarm (S12/E03)", null)] // and here not even 145
    [InlineData("Böller-Alarm (S2024/E06)", null)] // counts by years
    [InlineData("Böller-Alarm", null)]
    [InlineData("", null)] // gone
    public async Task CompleteAsync_ShouldAskTheArd_WhenKikaIsNotSure(string title, int? expected)
    {
        // Arrange: 144 is missing
        SetUpEpisode("alarm", Alarm, 12, 149, new KikaReference("page"));
        List(12, "145-149");
        List(11, "131-143");
        _ardMock.Setup(x => x.GetProgrammeAsync("page", It.IsAny<CancellationToken>())).ReturnsAsync(new BroadcasterProgramme(title, null, TimeSpan.Zero, [], []));

        // Act
        var group = await CompleteAsync();

        // Assert
        Assert.Equal(expected, group.EpisodeNumber);
    }

    [Theory]
    [InlineData("Böller-Alarm (S12/E06)", "ZDF-tivi", "Tiere bis unters Dach", 6)]
    [InlineData("Böller-Alarm (S12/E06)", "ZDF", "Tiere bis unters Dach - Die Serie", 6)]
    [InlineData("Böller-Alarm (S12/E06)", "ZDF", "Karambolage", null)] // the same title of another series
    [InlineData("Böller-Alarm (S12/E06)", "KiKA", "Tiere bis unters Dach", null)]
    [InlineData("Der große Böller-Alarm (S12/E06)", "ZDF", "Tiere bis unters Dach", null)] // another episode
    [InlineData("Böller-Alarm (S2024/E06)", "ZDF", "Tiere bis unters Dach", null)]
    public async Task CompleteAsync_ShouldFindTheSameEpisodeOfTheZdf_InMediathekView(string title, string channel, string topic, int? expected)
    {
        // Arrange
        SetUpEpisode("alarm", Alarm, 12, 149, new KikaReference(null));
        SetUpSearch(CreateEntry("other", title) with { Channel = channel, Topic = topic });

        // Act
        var group = await CompleteAsync();

        // Assert
        Assert.Equal(expected, group.EpisodeNumber);
        _apiMock.Verify(x => x.SearchAsync(It.Is<ApiQueryDto>(query => query.Queries.Single().Query == "Böller-Alarm"), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task CompleteAsync_ShouldNeedOneEpisodeOnly_ForAllOfTheSeason()
    {
        // Arrange: only one of them has a page at the ARD
        SetUpEpisode("alarm", Alarm, 12, 149);
        SetUpEpisode("lamb", "148. Rettet das Lamm!", 12, 148);
        _listed.Add(new KikaEpisode("146. Das Geheimnis des Papageis", Series, 12, 146, new KikaReference("page")));
        _ardMock.Setup(x => x.GetProgrammeAsync("page", It.IsAny<CancellationToken>())).ReturnsAsync(new BroadcasterProgramme("Das Geheimnis des Papageis (S12/E03)", null, TimeSpan.Zero, [], []));

        // Act: also in a later run, when nothing is listed any more
        var groups = await CompleteAsync(_finder, CreateEntry("alarm", Alarm), CreateEntry("lamb", "148. Rettet das Lamm!"));
        _listed.Clear();
        SetUpEpisode("next", "150. Neu", 12, 150);
        var later = Assert.Single(await CompleteAsync(CreateFinder(), CreateEntry("next", "150. Neu")));

        // Assert
        Assert.Equal([6, 5, 7], groups.Append(later).Select(group => group.EpisodeNumber));
        _kikaMock.Verify(x => x.GetSeasonsAsync(Series, It.IsAny<IReadOnlyCollection<int>>(), It.IsAny<CancellationToken>()), Times.Once);
        _ardMock.Verify(x => x.GetProgrammeAsync("page", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task CompleteAsync_ShouldGoOnWithTheNextEpisode_WhenThePageOfOneCannotBeRead()
    {
        // Arrange
        SetUpEpisode("alarm", Alarm, 12, 149, new KikaReference("busy"));
        _listed.Add(new KikaEpisode("146. Das Geheimnis des Papageis", Series, 12, 146, new KikaReference("page")));
        _ardMock.Setup(x => x.GetProgrammeAsync("busy", It.IsAny<CancellationToken>())).ThrowsAsync(new BroadcasterBusyException(null));
        _ardMock.Setup(x => x.GetProgrammeAsync("page", It.IsAny<CancellationToken>())).ReturnsAsync(new BroadcasterProgramme("Das Geheimnis des Papageis (S12/E03)", null, TimeSpan.Zero, [], []));

        // Act
        var group = await CompleteAsync();

        // Assert
        Assert.Equal((12, 6), (group.SeasonNumber, group.EpisodeNumber));
    }

    [Theory]
    [InlineData("page")]
    [InlineData("list")]
    [InlineData("busy")]
    [InlineData("ard")]
    [InlineData("zdf")]
    public async Task CompleteAsync_ShouldLetAnEpisodeWait_WithoutAnAnswer(string failing)
    {
        // Arrange: with the next answer it has another name
        SetUpEpisode("alarm", Alarm, 12, 149, new KikaReference(failing == "zdf" ? null : "page"));
        switch (failing)
        {
            case "page":
                _kikaMock.Setup(x => x.GetEpisodeAsync("alarm", It.IsAny<CancellationToken>())).ReturnsAsync((KikaEpisode?)null);
                break;
            case "list":
                _kikaMock.Setup(x => x.GetSeasonsAsync(Series, It.IsAny<IReadOnlyCollection<int>>(), It.IsAny<CancellationToken>())).ReturnsAsync((KikaSeries?)null);
                break;
            case "busy": // the ARD, so KiKA is still asked about the others
                _ardMock.Setup(x => x.GetProgrammeAsync("page", It.IsAny<CancellationToken>())).ThrowsAsync(new BroadcasterBusyException(null));
                SetUpEpisode("first", "1. Hundeherz", 1, 1);
                await CompleteAsync(_finder, CreateEntry("alarm", Alarm));
                Assert.Single(await CompleteAsync(_finder, CreateEntry("first", "1. Hundeherz")));
                break;
            case "ard":
                _ardMock.Setup(x => x.GetProgrammeAsync("page", It.IsAny<CancellationToken>())).ReturnsAsync((BroadcasterProgramme?)null);
                break;
            default:
                _apiMock.Setup(x => x.SearchAsync(It.IsAny<ApiQueryDto>(), It.IsAny<CancellationToken>())).ThrowsAsync(new MediathekConnectionException("offline"));
                break;
        }

        // Act
        var groups = await CompleteAsync(_finder, CreateEntry("alarm", Alarm));

        // Assert
        Assert.Empty(groups);
    }

    [Theory]
    [InlineData(null, 149)]
    [InlineData(12, null)]
    [InlineData(500, 1)]
    public async Task CompleteAsync_ShouldLeaveAnEntryAlone_WithoutASeason(int? season, int? number)
    {
        // Arrange
        SetUpEpisode("alarm", Alarm, season, number);

        // Act
        var group = await CompleteAsync();

        // Assert
        Assert.Equal((null, null, null), (group.SeasonNumber, group.EpisodeNumber, group.Type));
    }

    [Theory]
    [InlineData(true, "S12E06 - Böller-Alarm.mkv")]
    [InlineData(false, "149 - Böller-Alarm.mkv")]
    [InlineData(null, "149 - Böller-Alarm.mkv")]
    public async Task Subscription_ShouldNameTheFile_BySeasonAndEpisode(bool? option, string expected)
    {
        // Arrange
        SetUpEpisode("alarm", Alarm, 12, 149);
        List(12, "144-149");
        List(11, "143");
        SetUpSearch(CreateEntry("alarm", Alarm));
        var configuration = new PluginConfiguration { Paths = { DefaultSubscriptionShowPath = "/serien", DefaultSubscriptionMoviePath = "/filme" } };
        var processor = SubscriptionProcessorFactory.Create(
            _apiMock.Object,
            _parser,
            Mock.Of<IConfigurationProvider>(provider => provider.Configuration == configuration && provider.ConfigurationOrNull == configuration),
            kikaClient: _kikaMock.Object);
        var subscription = new Subscription { Id = Guid.NewGuid(), Name = "Tiere bis unters Dach", Download = new DownloadSettings { SearchKikaSeasons = option } };

        // Act
        var jobs = await processor.GetJobsForSubscriptionAsync(subscription, false, CancellationToken.None);

        // Assert
        Assert.Equal(expected, Path.GetFileName(Assert.Single(Assert.Single(jobs).DownloadItems).DestinationPath));
    }

    private static ResultItemDto CreateEntry(string id, string title) => new()
    {
        Id = id,
        Channel = "KiKA",
        Topic = "Tiere bis unters Dach",
        Title = title,
        Description = string.Empty,
        Timestamp = new DateTimeOffset(2026, 12, 10, 14, 10, 0, TimeSpan.Zero),
        Duration = TimeSpan.FromMinutes(27),
        WebsiteUrl = $"https://www.kika.de/tiere-bis-unters-dach/videos/{id}",
        VideoUrls = [new VideoUrlDto { Url = $"https://example.org/{id}.mp4", Quality = 3 }],
        SubtitleUrls = [],
        ExternalIds = [],
    };

    private static Task<IReadOnlyList<ResultGroupDto>> CompleteAsync(KikaEpisodeFinder finder, params ResultItemDto[] entries) =>
        finder.CompleteAsync(entries.Select(ResultGroupDto.FromSingleVersion).ToList(), keepUnanswered: false, CancellationToken.None);

    // The entry itself stays the same, only its group gets a number.
    private async Task<ResultGroupDto> CompleteAsync()
    {
        var entry = CreateEntry("alarm", Alarm);
        var group = Assert.Single(await CompleteAsync(_finder, entry));
        Assert.Same(entry, Assert.Single(group.Versions));
        return group;
    }

    private KikaEpisodeFinder CreateFinder() => new(_kikaMock.Object, _ardMock.Object, _apiMock.Object, _parser, _cache, Mock.Of<ILogger<KikaEpisodeFinder>>());

    private void SetUpEpisode(string id, string title, int? season, int? number, KikaReference? reference = null) =>
        _kikaMock.Setup(x => x.GetEpisodeAsync(id, It.IsAny<CancellationToken>())).ReturnsAsync(new KikaEpisode(title, Series, season, number, reference));

    private void SetUpSearch(params ResultItemDto[] entries) => _apiMock
        .Setup(x => x.SearchAsync(It.IsAny<ApiQueryDto>(), It.IsAny<CancellationToken>()))
        .ReturnsAsync(new QueryResultDto { QueryInfo = new QueryInfoDto { TotalResults = entries.Length }, Groups = entries.Select(ResultGroupDto.FromSingleVersion).ToList() });

    // "131-143" or "144,149"
    private void List(int season, string numbers) => _listed.AddRange(numbers
        .Split(',', StringSplitOptions.RemoveEmptyEntries)
        .Select(range => range.Split('-').Select(int.Parse).ToList())
        .SelectMany(range => Enumerable.Range(range[0], range[^1] - range[0] + 1))
        .Select(number => new KikaEpisode($"{number}. Folge", Series, season, number, null)));
}
