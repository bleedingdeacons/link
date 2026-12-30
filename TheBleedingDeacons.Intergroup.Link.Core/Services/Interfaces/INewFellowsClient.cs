using TheBleedingDeacons.Intergroup.Link.Models;

namespace TheBleedingDeacons.Intergroup.Link.Services.Interfaces;

/// <summary>The record of who has joined Link.</summary>
public interface INewFellowsClient
{
	/// <summary>
	/// The members who joined Link most recently and are to be welcomed, newest first,
	/// or null when they could not be asked for. See <see cref="NewFellow"/>.
	/// </summary>
	Task<IReadOnlyList<NewFellow>?> FetchNewFellowsAsync(string token, CancellationToken cancellationToken = default);
}
