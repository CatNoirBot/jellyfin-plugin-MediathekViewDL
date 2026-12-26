using System;
using System.Collections.Generic;
using MediathekView.Api.Models.Enums;
using MediathekView.Api.Models.ResourceItem;

namespace Broadcasters.Api;

/// <summary>
/// What a page of the ARD or ZDF Mediathek says about a programme.
/// </summary>
/// <param name="Title">The title.</param>
/// <param name="Type">What it is, or null if the broadcaster does not say it.</param>
/// <param name="Duration">The duration, zero if it is unknown.</param>
/// <param name="Versions">The versions, none if it cannot be watched.</param>
/// <param name="Subtitles">The subtitles, which fit all versions.</param>
public sealed record BroadcasterProgramme(string Title, ResultGroupType? Type, TimeSpan Duration, IReadOnlyList<ProgrammeVersion> Versions, IReadOnlyList<SubtitleUrlDto> Subtitles)
{
    /// <summary>
    /// Gets the answer for a page that does not exist.
    /// </summary>
    public static BroadcasterProgramme NotFound { get; } = new(string.Empty, null, TimeSpan.Zero, [], []);

    /// <summary>
    /// Gets the season, or null if the broadcaster does not name it. The ARD only does if the series has a single one, those with
    /// several have it in the titles.
    /// </summary>
    public int? Season { get; init; }

    /// <summary>
    /// Gets the number of the episode within the season, or null if the broadcaster does not name it.
    /// </summary>
    public int? Episode { get; init; }
}
