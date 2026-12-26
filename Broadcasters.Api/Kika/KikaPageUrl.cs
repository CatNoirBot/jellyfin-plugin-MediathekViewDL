using System;
using System.Text.RegularExpressions;

namespace Broadcasters.Api.Kika;

/// <summary>
/// Reads the video from the address of its page at KiKA.
/// </summary>
public static partial class KikaPageUrl
{
    /// <summary>
    /// Gets the ID of a video.
    /// </summary>
    /// <param name="url">The address of the page, "https://www.kika.de/tiere-bis-unters-dach/videos/hundeherz-s-e-100".</param>
    /// <returns>The ID, or null if it is no page of a video at KiKA.</returns>
    public static string? GetVideo(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri)
        && (uri.Host.Equals("kika.de", StringComparison.OrdinalIgnoreCase) || uri.Host.EndsWith(".kika.de", StringComparison.OrdinalIgnoreCase))
        && VideoPage().Match(uri.AbsolutePath) is { Success: true } match
            ? Uri.UnescapeDataString(match.Groups["id"].Value)
            : null;

    // Some have a folder in between, ".../videos/audiodeskription/<ID>"
    [GeneratedRegex("/videos/(?:.*/)?(?<id>[^/]+)/?$")]
    private static partial Regex VideoPage();
}
