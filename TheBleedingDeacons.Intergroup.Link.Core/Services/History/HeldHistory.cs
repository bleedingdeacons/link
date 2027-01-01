using TheBleedingDeacons.Intergroup.Link.Models;
using TheBleedingDeacons.Intergroup.Link.Services.Interfaces;

namespace TheBleedingDeacons.Intergroup.Link.Services;

/// <summary>
/// What a phone holds, and the rules for what happens to it: what a second copy of a
/// message may change, what a clear leaves behind, whose messages these are.
///
/// <para>Each rule answers the history as it should be next, and changes nothing itself.
/// One with nothing to do answers this same object, which is how
/// <see cref="JsonMessageHistory"/> knows there is nothing to write.</para>
/// </summary>
/// <param name="Messages">What was sent to this member, by id.</param>
/// <param name="ClearedUpTo">How far a clear had reached, or 0.</param>
/// <param name="MemberId">Whose this is, or 0 when nobody has said.</param>
internal sealed record HeldHistory(Dictionary<long, LinkMessage> Messages, long ClearedUpTo, long MemberId = 0)
{
	/// <summary>
	/// The highest id a poll has collected. 0 on every HeldHistory built
	/// without saying otherwise, so a reset or an adoption starts the
	/// next member's poll from the beginning.
	/// </summary>
	public long PolledUpTo { get; init; }

	/// <summary>
	/// How far a clear reached among sent copies. 0 on every HeldHistory built
	/// without saying otherwise, so an adoption takes it with the rest.
	/// A reset carries it, as it carries the clear mark.
	/// </summary>
	public long SentClearedUpTo { get; init; }

	/// <summary>What the directory last said each sender is called.</summary>
	public Dictionary<long, string> SenderNames { get; init; } = [];

	/// <summary>When the directory last answered, in Unix seconds, or 0.</summary>
	public long SenderNamesFetchedAt { get; init; }

	/// <summary>
	/// What this member has sent. Empty on every HeldHistory built without
	/// saying otherwise, which is what makes a clear, a reset and an
	/// adoption take the sent copies with the inbox.
	/// </summary>
	public Dictionary<long, SentMessage> Sent { get; init; } = [];

	/// <summary>
	/// Messages deleted one at a time, and the newest of those a clear
	/// removed, as the id each answered. Empty on every HeldHistory built
	/// without saying otherwise, because an adoption must not carry them
	/// over. A clear and a reset carry them on purpose — see
	/// <see cref="Cleared"/> and <see cref="SignedOut"/>.
	/// </summary>
	public Dictionary<long, long> Deleted { get; init; } = [];

	public static HeldHistory Nothing() => new([], 0);

	/// <remarks>
	/// A file written before the poll kept its own mark reads it as 0, so
	/// the first sync after upgrading asks from the clear mark, or from the
	/// beginning. That is deliberate: it collects whatever a later push
	/// once hid. What is already held is replaced in place, what was
	/// deleted stays deleted, and nothing already held counts as received.
	/// </remarks>
	public long PollFrom => Math.Max(PolledUpTo, ClearedUpTo);

	/// <summary>
	/// Whether this store can answer for this member. No owner recorded
	/// counts as yes: see <see cref="IHistoryBackup.MergeAsync"/>.
	/// </summary>
	public bool BelongsTo(long memberId) =>
		memberId > 0 && (MemberId == 0 || MemberId == memberId);

	public List<LinkMessage> MessagesNewestFirst() => [.. Messages.Values.OrderByDescending(m => m.Id)];

	public List<SentMessage> SentNewestFirst() => [.. Sent.Values.OrderByDescending(m => m.Id)];

	public List<DeletedMessage> DeletedNewestFirst() =>
		[.. Deleted.OrderByDescending(d => d.Key).Select(d => new DeletedMessage(d.Key, d.Value))];

	public HeldHistory WithMessages(IEnumerable<LinkMessage> incoming)
	{
		var kept = new Dictionary<long, LinkMessage>(Messages);

		foreach (var message in incoming)
		{
			// Deleted here stays deleted. A committee this member
			// sits on receives what they sent it, so the same id can
			// arrive after the member has already deleted their copy.
			if (Deleted.ContainsKey(message.Id))
			{
				continue;
			}

			// Replace rather than skip. The same message arrives by
			// push and again by poll, and only the poll's copy carries
			// the read flag — a store that ignored the second copy
			// would show a message as unread forever after it was read
			// on another device.
			//
			// The one thing not to lose is a local read that has not
			// reached the server yet, which is why a locally-read
			// message keeps its flag when the incoming copy is unread.
			var merged = message;

			if (kept.TryGetValue(message.Id, out var existing))
			{
				if (existing.IsRead && !message.IsRead)
				{
					merged = merged with { ReadAt = existing.ReadAt };
				}

				// An acknowledgement the server has already accepted
				// is not undone by a second copy arriving, which never
				// carries the flag: it is this phone's, not the
				// payload's.
				if (existing.Acknowledged)
				{
					merged = merged with { Acknowledged = true };
				}
			}

			kept[message.Id] = merged;
		}

		return this with { Messages = kept };
	}

	/// <summary>The poll mark only ever moves forwards.</summary>
	public HeldHistory PolledTo(long messageId) =>
		messageId <= PolledUpTo ? this : this with { PolledUpTo = messageId };

	public HeldHistory WithRead(long messageId, long at) =>
		Messages.TryGetValue(messageId, out var message) && !message.IsRead
			? this with { Messages = new Dictionary<long, LinkMessage>(Messages) { [messageId] = message with { ReadAt = at } } }
			: this;

	public HeldHistory WithAcknowledged(IEnumerable<long> messageIds)
	{
		// A message cleared between the acknowledgement going out
		// and coming back is simply not there to mark.
		var marked = messageIds
			.Where(id => Messages.TryGetValue(id, out var message) && !message.Acknowledged)
			.ToList();

		if (marked.Count == 0)
		{
			return this;
		}

		var kept = new Dictionary<long, LinkMessage>(Messages);

		foreach (var id in marked)
		{
			kept[id] = kept[id] with { Acknowledged = true };
		}

		return this with { Messages = kept };
	}

	public HeldHistory WithSent(SentMessage message) =>
		this with { Sent = new Dictionary<long, SentMessage>(Sent) { [message.Id] = message } };

	/// <param name="changed">The ids of the sent messages whose counts moved.</param>
	public HeldHistory WithReceipts(IEnumerable<MessageReceipt> receipts, out IReadOnlyList<long> changed)
	{
		var sent = new Dictionary<long, SentMessage>(Sent);
		var moved = new List<long>();

		foreach (var receipt in receipts)
		{
			if (!sent.TryGetValue(receipt.Id, out var before))
			{
				continue;
			}

			var after = before.With(receipt);
			if (after != before)
			{
				sent[receipt.Id] = after;
				moved.Add(receipt.Id);
			}
		}

		changed = moved;

		return moved.Count > 0 ? this with { Sent = sent } : this;
	}

	public HeldHistory Without(long messageId)
	{
		// Both copies, when there are two: a message to a committee
		// this member sits on is held as sent and as received, under
		// the same id, and deleting one would leave the other showing.
		var received = Messages.GetValueOrDefault(messageId);
		var sent = Sent.GetValueOrDefault(messageId);

		if (received is null && sent is null)
		{
			return this;
		}

		var messages = new Dictionary<long, LinkMessage>(Messages);
		var outbox = new Dictionary<long, SentMessage>(Sent);
		messages.Remove(messageId);
		outbox.Remove(messageId);

		// Where the next poll starts is left alone. The Deleted record
		// is what stops a poll putting this straight back, and
		// WithMessages honours it. This used to raise the clear mark to
		// the highest id held instead, which, when that id had come by
		// push, also skipped any earlier message whose push dropped.
		return this with
		{
			Messages = messages,
			Sent = outbox,
			Deleted = new Dictionary<long, long>(Deleted) { [messageId] = sent?.ReplyToId ?? received!.ReplyToId },
		};
	}

	/// <summary>
	/// Nothing held, a mark for how far it had got, and the ids just below the mark.
	///
	/// <para>A poll asks for everything above where the last one got to, so
	/// forgetting that too sent the next poll back to zero and the server
	/// refilled the inbox seconds later, in front of a member who had just
	/// been told it was cleared.</para>
	///
	/// <para><b>The mark alone is not enough.</b> A poll also looks a little way
	/// below it, for messages that arrive late: see
	/// <see cref="FirebaseInbox.LateArrivalOverlap"/>. So whatever was removed from
	/// there is remembered as deleted. Refusing everything below the mark instead
	/// would hide the late arrivals, which this member has never seen.</para>
	/// </summary>
	public HeldHistory Cleared()
	{
		var highest = Messages.Count == 0 ? 0 : Messages.Keys.Max();

		// Deleted ids too. Most of their records go with the clear, and
		// a deleted message can sit above everything held — one that
		// came by push and was deleted before any poll collected it.
		var deleted = Deleted.Count == 0 ? 0 : Deleted.Keys.Max();

		// Never walk the mark backwards: clearing an inbox that is
		// already empty must not un-clear the one cleared before it.
		var mark = Math.Max(Math.Max(highest, deleted), ClearedUpTo);

		var lookedAtAgain = mark - FirebaseInbox.LateArrivalOverlap;
		var gone = Deleted.Where(d => d.Key > lookedAtAgain)
			.Concat(Messages.Values.Where(m => m.Id > lookedAtAgain)
				.Select(m => KeyValuePair.Create(m.Id, m.ReplyToId)))
			.DistinctBy(d => d.Key)
			.ToDictionary();

		// Sent copies get a mark of their own, for a backup made before
		// this clear to be held to. Not folded into the one above: that
		// one is where the next poll starts, and a sent id can sit above
		// messages to this member that no poll has collected yet.
		var sent = Sent.Count == 0 ? 0 : Sent.Keys.Max();

		// The owner is carried across. Clearing is a member emptying
		// their own inbox, not handing the phone on — and a store that
		// forgot whose it was would be adopted by the next sign-in as
		// though it were nobody's. So is the poll mark, which says
		// nothing about any message.
		return new HeldHistory([], mark, MemberId)
		{
			SenderNames = SenderNames,
			SenderNamesFetchedAt = SenderNamesFetchedAt,
			PolledUpTo = PolledUpTo,
			SentClearedUpTo = Math.Max(sent, SentClearedUpTo),
			Deleted = gone,
		};
	}

	/// <summary>
	/// What stays when this member signs out, or null when nothing is worth keeping.
	///
	/// <para><b>That is the clear mark and the deleted ids, against the
	/// member who set them.</b> Until 2026-10-31 the file was deleted
	/// outright, so a member who cleared, signed out and signed
	/// back in had everything they cleared fetched straight back. The poll
	/// mark goes, so what they had not cleared comes back to them; and a
	/// different member signing in is adopted onto an empty store, mark
	/// and all, exactly as before.</para>
	/// </summary>
	public HeldHistory? SignedOut() =>
		MemberId > 0 && (ClearedUpTo > 0 || SentClearedUpTo > 0 || Deleted.Count > 0)
			? new HeldHistory([], ClearedUpTo, MemberId)
			{
				Deleted = Deleted,
				SentClearedUpTo = SentClearedUpTo,
				SenderNames = SenderNames,
				SenderNamesFetchedAt = SenderNamesFetchedAt,
			}
			: null;

	/// <summary>
	/// The same member signing back in — after a revoked token, a rotated
	/// salt, or their own sign-out from another device — finds their
	/// messages still theirs.
	///
	/// <para>For somebody else, or a store from before owners were recorded,
	/// it is emptied rather than kept, and the mark goes with it so the
	/// new member fetches their own history from the beginning.</para>
	/// </summary>
	public HeldHistory AdoptedBy(long memberId) =>
		memberId > 0 && MemberId == memberId ? this : new HeldHistory([], 0, memberId);

	public HeldHistory WithSenderNames(IReadOnlyDictionary<long, string> names, long fetchedAt) =>
		this with { SenderNames = new Dictionary<long, string>(names), SenderNamesFetchedAt = fetchedAt };
}
