using TheBleedingDeacons.Intergroup.Link.Models;

namespace TheBleedingDeacons.Intergroup.Link.Services.Interfaces;

/// <summary>
/// What a member can get rid of on this phone: one message, or all of them. Neither unsends
/// anything or tells the server.
/// </summary>
public interface IMessageRemoval
{
	/// <summary>
	/// Delete this phone's copy of one message, received or sent.
	///
	/// <para>Like <see cref="ClearAsync"/>, and for the same reasons: it
	/// does not unsend anything and it does not tell the server. What
	/// stays behind is a <see cref="DeletedMessage"/> — two ids — so the
	/// conversation it sat in is not cut in two and a second copy
	/// arriving later is not taken back in.</para>
	/// </summary>
	Task DeleteAsync(long messageId, CancellationToken cancellationToken = default);

	/// <summary>
	/// Delete this phone's copies, and remember how far they reached so
	/// the next poll does not fetch them straight back. The member's
	/// choice; see the interface remarks.
	/// </summary>
	Task ClearAsync(CancellationToken cancellationToken = default);
}
