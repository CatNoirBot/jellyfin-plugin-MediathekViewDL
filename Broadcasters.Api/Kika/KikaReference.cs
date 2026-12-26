using System.Text.RegularExpressions;

namespace Broadcasters.Api.Kika;

/// <summary>
/// The same video at the broadcaster it comes from. KiKA is made by the ARD and the ZDF, and names it in "externalId".
/// </summary>
/// <param name="ArdProgramme">The ID of the page in the ARD Mediathek, or null if it comes from the ZDF.</param>
public sealed partial record KikaReference(string? ArdProgramme)
{
    /// <summary>
    /// Reads the reference.
    /// </summary>
    /// <param name="externalId">"ard-Y3JpZDovL3N3ci5kZS8xNzYyMDIwMg-dgs", "zdf-SCMS_b6cf6111-1707-4324-8d3c-4f5da23e0383-default" or
    /// "VOID0780ea7c-1000-467a-a4d4-75f61e7512c0".</param>
    /// <returns>The reference, or null if there is none.</returns>
    public static KikaReference? Parse(string? externalId) => ExternalId().Match(externalId ?? string.Empty) switch
    {
        { Success: false } => null,
        { Groups: var groups } => new KikaReference(groups["ard"] is { Success: true } ard ? ard.Value : null),
    };

    [GeneratedRegex("^(?:ard-(?<ard>.+?)(?:-(?:default|ad|dgs|ov))?|zdf-.+)$")]
    private static partial Regex ExternalId();
}
