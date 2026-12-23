using TheBleedingDeacons.Intergroup.Link.Models;

namespace TheBleedingDeacons.Intergroup.Link.Services.Interfaces;

/// <summary>What this phone holds, for a screen to show. Reading changes nothing.</summary>
public interface IMessageReader
{
	/// <summary>Everything held, newest first.</summary>
	Task<IReadOnlyList<LinkMessage>> AllAsync(CancellationToken cancellationToken = default);

	/// <summary>
	/// What this member has sent from this phone, newest first.
	///
	/// <para>In the same store as the inbox, so it is cleared, reset and
	/// adopted with it — a phone handed on must not carry away what its
	/// last member wrote any more than what they were sent.</para>
	/// </summary>
	Task<IReadOnlyList<SentMessage>> SentAsync(CancellationToken cancellationToken = default);

	/// <summary>
	/// What is left of the messages deleted one at a time, for
	/// <see cref="Conversations.Build"/> to walk a conversation through.
	/// </summary>
	Task<IReadOnlyList<DeletedMessage>> DeletedAsync(CancellationToken cancellationToken = default);
}
