using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;

namespace Broadcasters.Api.Kika;

/// <inheritdoc />
public class KikaClient : IKikaClient
{
    private const string Address = "https://www.kika.de/_next-api/proxy/v1/";

    // A page has 12 episodes, and no season as many as this. It only keeps a wrong answer from going on for ever.
    private const int MaxPages = 40;

    private readonly HttpClient _httpClient;
    private readonly ILogger<KikaClient> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="KikaClient"/> class.
    /// </summary>
    /// <param name="httpClient">The HTTP client.</param>
    /// <param name="logger">The logger.</param>
    public KikaClient(HttpClient httpClient, ILogger<KikaClient> logger)
    {
        _httpClient = httpClient;
        _logger = logger;
    }

    /// <summary>
    /// Gets how long one request may take.
    /// </summary>
    internal TimeSpan RequestTimeout { get; init; } = TimeSpan.FromSeconds(20);

    /// <inheritdoc />
    public async Task<KikaEpisode?> GetEpisodeAsync(string video, CancellationToken cancellationToken)
    {
        var answer = await AskAsync<Video>($"videos/{Uri.EscapeDataString(video)}", cancellationToken).ConfigureAwait(false);
        return !answer.IsReadable ? null
            : answer.Content is { } found ? new KikaEpisode(found.Title ?? string.Empty, found.Brand?.Id, ReadNumber(found.Season), ReadNumber(found.EpisodeNumber), KikaReference.Parse(found.ExternalId))
            : KikaEpisode.NotFound;
    }

    /// <inheritdoc />
    public async Task<KikaSeries?> GetSeasonsAsync(string series, IReadOnlyCollection<int> seasons, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(seasons);

        var answer = await AskAsync<Series>($"brands/{Uri.EscapeDataString(series)}", cancellationToken).ConfigureAwait(false);
        if (!answer.IsReadable)
        {
            return null;
        }

        var title = answer.Content?.Title ?? string.Empty;
        var episodes = new List<KikaEpisode>();
        if (answer.Content?.VideoSubchannel?.Id is not { } list)
        {
            return new KikaSeries(title, episodes);
        }

        foreach (var season in seasons)
        {
            for (var number = 0; number < MaxPages; number++)
            {
                var page = await AskAsync<Page>(
                    string.Create(CultureInfo.InvariantCulture, $"videosubchannels/{Uri.EscapeDataString(list)}/videos?page={number}&season={season}&videoType=mainContent&platform=kikade"),
                    cancellationToken).ConfigureAwait(false);
                if (!page.IsReadable)
                {
                    // Half a season could look like a whole one.
                    return null;
                }

                episodes.AddRange((page.Content?.Content ?? []).OfType<ListedVideo>()
                    .Select(video => new KikaEpisode(video.Title ?? string.Empty, series, ReadNumber(video.VideoDetails?.Season), ReadNumber(video.VideoDetails?.EpisodeNumber), KikaReference.Parse(video.ExternalId)))
                    .Where(episode => episode.Season == season));
                if (page.Content is not { Content.Count: > 0, Links.Next: not null })
                {
                    break;
                }
            }
        }

        return new KikaSeries(title, episodes);
    }

    private static int? ReadNumber(string? text) => int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : null;

    private async Task<(bool IsReadable, T? Content)> AskAsync<T>(string path, CancellationToken cancellationToken)
        where T : class
    {
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(RequestTimeout);
            using var response = await _httpClient.GetAsync(new Uri(Address + path), timeout.Token).ConfigureAwait(false);
            if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone)
            {
                return (true, null);
            }

            if (response.StatusCode == HttpStatusCode.TooManyRequests)
            {
                throw new BroadcasterBusyException(response.Headers.RetryAfter?.Delta);
            }

            response.EnsureSuccessStatusCode();
            return (true, await response.Content.ReadFromJsonAsync<T>(timeout.Token).ConfigureAwait(false));
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested && ex is HttpRequestException or JsonException or OperationCanceledException)
        {
            _logger.LogWarning("Could not ask KiKA for {Path}: {Error}", path, ex.Message);
            return (false, null);
        }
    }

    private sealed record Video(string? Title, string? Season, string? EpisodeNumber, string? ExternalId, Reference? Brand);

    private sealed record Series(string? Title, Reference? VideoSubchannel);

    private sealed record Reference(string? Id);

    private sealed record Page(IReadOnlyList<ListedVideo?>? Content, Links? Links);

    private sealed record Links(string? Next);

    private sealed record ListedVideo(string? Title, string? ExternalId, VideoDetails? VideoDetails);

    private sealed record VideoDetails(string? Season, string? EpisodeNumber);
}
