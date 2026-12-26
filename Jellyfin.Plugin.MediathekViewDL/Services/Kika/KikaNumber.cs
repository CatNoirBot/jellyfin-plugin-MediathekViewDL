namespace Jellyfin.Plugin.MediathekViewDL.Services.Kika;

/// <summary>
/// The number of an episode of KiKA.
/// </summary>
/// <param name="Season">The season.</param>
/// <param name="Episode">The number within the season.</param>
public sealed record KikaNumber(int Season, int Episode);
