using System.Threading;
using System.Threading.Tasks;

namespace Broadcasters.Api.Zdf;

/// <summary>
/// Asks the ZDF Mediathek itself, what its app asks. The website needs a key for the same, the app does not.
/// </summary>
public interface IZdfClient
{
    /// <summary>
    /// Gets what the page of a programme says about it.
    /// </summary>
    /// <param name="programme">The ID of the page, see <see cref="ZdfPageUrl.GetProgramme"/>.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The programme, or null if there was no answer that can be read. A page the app does not know has no versions.</returns>
    /// <exception cref="BroadcasterBusyException">The ZDF was asked too often.</exception>
    /// <exception cref="AgeRestrictionException">The ZDF does not show it by day.</exception>
    Task<BroadcasterProgramme?> GetProgrammeAsync(string programme, CancellationToken cancellationToken);
}
