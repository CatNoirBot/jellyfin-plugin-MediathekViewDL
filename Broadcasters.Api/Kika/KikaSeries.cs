using System.Collections.Generic;

namespace Broadcasters.Api.Kika;

/// <summary>
/// A series of KiKA with some of its episodes.
/// </summary>
/// <param name="Title">The title.</param>
/// <param name="Episodes">The episodes. Only those that can be watched now, so some can be missing.</param>
public sealed record KikaSeries(string Title, IReadOnlyList<KikaEpisode> Episodes);
