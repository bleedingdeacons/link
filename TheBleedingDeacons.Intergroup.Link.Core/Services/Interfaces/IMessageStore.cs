using TheBleedingDeacons.Intergroup.Link.Models;

namespace TheBleedingDeacons.Intergroup.Link.Services.Interfaces;

/// <summary>
/// What fetching and sending keeps: the messages themselves, and how far the poll and the
/// receipts have got.
/// </summary>
public interface IMessageStore : IMessageReader
{
	/// <summary>
	/// Add or replace messages, keyed by id.
	///
	/// <para>Replace rather than skip: the same message arrives by push
	/// and again by poll, and the poll's copy carries the read flag. A
	/// store that ignored the second copy would show a message as unread
	/// forever after it was read on another device.</para>
	/// </summary>
	Task SaveAsync(IEnumerable<LinkMessage> messages, CancellationToken cancellationToken = default);

	/// <summary>
	/// Where the next poll should start: the highest id a poll has
	/// collected, the point a clear reached, or 0 when neither applies.
	///
	/// <para><b>Not the highest id held.</b> A push puts a message in the
	/// history without saying anything about the ones before it. Ids are
	/// shared across the whole fellowship, so a gap below a pushed message
	/// cannot be told apart from messages that were somebody else's. Until
	/// 2026-10-03 the poll started from the highest id held: message 9's
	/// push dropped, message 10's arrived, and the next sync asked for
	/// everything above 10, so 9 never came. Only
	/// <see cref="MarkPolledAsync"/> moves this, and only a sync calls
	/// that.</para>
	///
	/// <para>The higher of the two, not the newer. Taking whichever was set
	/// last would, after a clear, ask for everything just cleared.</para>
	/// </summary>
	Task<long> PollFromAsync(CancellationToken cancellationToken = default);

	/// <summary>
	/// Record that a poll has collected everything it is going to up to
	/// <paramref name="messageId"/>. Never moves the mark backwards.
	/// </summary>
	Task MarkPolledAsync(long messageId, CancellationToken cancellationToken = default);

	Task MarkReadAsync(long messageId, CancellationToken cancellationToken = default);

	/// <summary>
	/// Record that Fellowship has accepted this phone's acknowledgement of
	/// these messages. See <see cref="LinkMessage.Acknowledged"/>.
	/// </summary>
	Task MarkAcknowledgedAsync(IEnumerable<long> messageIds, CancellationToken cancellationToken = default);

	/// <summary>Keep a copy of a message this phone has just sent.</summary>
	Task SaveSentAsync(SentMessage message, CancellationToken cancellationToken = default);

	/// <summary>
	/// Apply the server's latest counts to the sent messages they are for.
	/// Answers the ids of those that changed, or nothing.
	/// </summary>
	Task<IReadOnlyList<long>> ApplyReceiptsAsync(IEnumerable<MessageReceipt> receipts, CancellationToken cancellationToken = default);
}
