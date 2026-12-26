using System;
using System.Text.RegularExpressions;

namespace Broadcasters.Api.Zdf;

/// <summary>
/// Reads the programme from the address of its page at the ZDF or 3sat.
/// </summary>
public static partial class ZdfPageUrl
{
    /// <summary>
    /// Gets the ID of a programme. All versions share one page.
    /// </summary>
    /// <param name="url">The address of the page, "https://www.zdf.de/video/serien/die-chefin-100/am-eigenen-leib-100".</param>
    /// <returns>The ID, or null if it is no page of these two. The app does not know those of ZDFheute.</returns>
    public static string? GetProgramme(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && Host().IsMatch(uri.Host) && Page().Match(uri.AbsolutePath) is { Success: true } match
            ? Uri.UnescapeDataString(match.Groups["id"].Value)
            : null;

    [GeneratedRegex(@"^(?:www\.)?(?:zdf|3sat)\.de$", RegexOptions.IgnoreCase)]
    private static partial Regex Host();

    [GeneratedRegex(@"/(?<id>[^/]+-\d+)(?:\.html)?/?$")]
    private static partial Regex Page();
}
