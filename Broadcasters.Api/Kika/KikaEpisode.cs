namespace Broadcasters.Api.Kika;

/// <summary>
/// What KiKA says about a video.
/// </summary>
/// <param name="Title">The title.</param>
/// <param name="Series">The ID of the series, or null if it does not belong to one.</param>
/// <param name="Season">The season, or null if KiKA does not name it.</param>
/// <param name="Number">The number of the episode, or null if KiKA does not name it. Most series count it through all seasons.</param>
/// <param name="Reference">The video at the broadcaster it comes from, or null if KiKA does not name it.</param>
public sealed record KikaEpisode(string Title, string? Series, int? Season, int? Number, KikaReference? Reference)
{
    /// <summary>
    /// Gets the answer for a page that does not exist.
    /// </summary>
    public static KikaEpisode NotFound { get; } = new(string.Empty, null, null, null, null);
}
