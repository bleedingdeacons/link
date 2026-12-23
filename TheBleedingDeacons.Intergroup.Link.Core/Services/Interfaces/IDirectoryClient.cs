using TheBleedingDeacons.Intergroup.Link.Models;

namespace TheBleedingDeacons.Intergroup.Link.Services.Interfaces;

/// <summary>The intergroup's member list, which only its own site holds.</summary>
public interface IDirectoryClient
{
	Task<FellowshipDirectory> FetchDirectoryAsync(string token, CancellationToken cancellationToken = default);
}
