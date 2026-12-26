using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Broadcasters.Api.Kika;

/// <summary>
/// Asks KiKA itself, what its own website asks.
/// </summary>
public interface IKikaClient
{
    /// <summary>
    /// Gets what KiKA says about a video.
    /// </summary>
    /// <param name="video">The ID of the video, see <see cref="KikaPageUrl.GetVideo"/>.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The episode, or null if there was no answer that can be read. A page that does not exist has no number.</returns>
    /// <exception cref="BroadcasterBusyException">KiKA was asked too often.</exception>
    Task<KikaEpisode?> GetEpisodeAsync(string video, CancellationToken cancellationToken);

    /// <summary>
    /// Gets a series with the episodes of some seasons.
    /// </summary>
    /// <param name="series">The ID of the series.</param>
    /// <param name="seasons">The seasons.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The series, or null if there was no answer that can be read. One that does not exist has no episodes.</returns>
    /// <exception cref="BroadcasterBusyException">KiKA was asked too often.</exception>
    Task<KikaSeries?> GetSeasonsAsync(string series, IReadOnlyCollection<int> seasons, CancellationToken cancellationToken);
}
