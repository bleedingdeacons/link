using TheBleedingDeacons.Intergroup.Link.Models;

namespace TheBleedingDeacons.Intergroup.Link.Services.Interfaces;

/// <summary>What the directory last called each sender, kept for when it can't be asked.</summary>
public interface ISenderNameStore
{
	/// <summary>What the directory last said each sender is called.</summary>
	Task<SenderNames> SenderNamesAsync(CancellationToken cancellationToken = default);

	/// <summary>Keep what the directory just said, replacing what it said before.</summary>
	Task RememberSenderNamesAsync(IReadOnlyDictionary<long, string> names, long fetchedAt, CancellationToken cancellationToken = default);
}
