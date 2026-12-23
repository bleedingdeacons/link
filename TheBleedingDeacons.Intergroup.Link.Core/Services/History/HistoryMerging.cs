using TheBleedingDeacons.Intergroup.Link.Models;
using TheBleedingDeacons.Intergroup.Link.Services.Interfaces;

namespace TheBleedingDeacons.Intergroup.Link.Services;

/// <summary>The rules for bringing a backup's history in alongside what a phone holds.</summary>
internal static class HistoryMerging
{
	/// <summary>
	/// The two sides as one store. See <see cref="IHistoryBackup.MergeAsync"/>.
	///
	/// <para><b>A sent copy answers to both marks, and a received message
	/// only to its own.</b> A clear from before sent copies had a mark left
	/// only the received one behind, and it reached past anything sent before
	/// it. A received message can sit between the two marks without having
	/// been cleared, because a poll goes on collecting above the received
	/// mark, so holding it to the sent mark would lose it.</para>
	///
	/// <para><b>The poll mark takes the higher of the two.</b> Whatever the
	/// backup's phone had collected below its mark is in the backup, or was
	/// removed by the member, and a poll fetching it again here would only
	/// repeat the work. The deleted ids are kept from both sides, including
	/// those a mark already covers: they are two numbers each, and they mean
	/// a late copy of the message is still refused.</para>
	/// </summary>
	public static HeldHistory Merge(long memberId, HeldHistory held, HistorySnapshot incoming, out int added, out int stayedGone)
	{
		var deleted = new Dictionary<long, long>(held.Deleted);

		foreach (var record in incoming.Deleted.Where(d => d is { Id: > 0 }))
		{
			// The pointer is what a conversation is walked through, so a
			// record with one beats a record without.
			if (!deleted.TryGetValue(record.Id, out var pointer) || pointer == 0)
			{
				deleted[record.Id] = record.ReplyToId;
			}
		}

		var gone = new HashSet<long>();

		var messages = new Dictionary<long, LinkMessage>();
		var sent = new Dictionary<long, SentMessage>();

		foreach (var message in held.Messages.Values)
		{
			if (deleted.ContainsKey(message.Id) || message.Id <= incoming.ClearedUpTo)
			{
				gone.Add(message.Id);
			}
			else
			{
				messages[message.Id] = message;
			}
		}

		var sentMarkOfBackup = Math.Max(incoming.ClearedUpTo, incoming.SentClearedUpTo);

		foreach (var message in held.Sent.Values)
		{
			if (deleted.ContainsKey(message.Id) || message.Id <= sentMarkOfBackup)
			{
				gone.Add(message.Id);
			}
			else
			{
				sent[message.Id] = message;
			}
		}

		var known = new HashSet<long>(held.Messages.Keys);
		known.UnionWith(held.Sent.Keys);

		var fresh = new HashSet<long>();

		foreach (var message in incoming.Messages.Where(m => m is { Id: > 0 }))
		{
			if (deleted.ContainsKey(message.Id) || message.Id <= held.ClearedUpTo)
			{
				gone.Add(message.Id);
				continue;
			}

			gone.Remove(message.Id);

			messages[message.Id] = messages.TryGetValue(message.Id, out var existing)
				? Joined(existing, message)
				: message;

			if (!known.Contains(message.Id))
			{
				fresh.Add(message.Id);
			}
		}

		var sentMarkHere = Math.Max(held.ClearedUpTo, held.SentClearedUpTo);

		foreach (var message in incoming.Sent.Where(m => m is { Id: > 0 }))
		{
			if (deleted.ContainsKey(message.Id) || message.Id <= sentMarkHere)
			{
				gone.Add(message.Id);
				continue;
			}

			gone.Remove(message.Id);

			sent[message.Id] = sent.TryGetValue(message.Id, out var existing)
				? Joined(existing, message)
				: message;

			if (!known.Contains(message.Id))
			{
				fresh.Add(message.Id);
			}
		}

		// One id held as both a sent and a received copy can lose one and
		// keep the other: a mark for received messages does not take the
		// sent copy. Only an id with nothing left counts as having gone.
		gone.ExceptWith(messages.Keys);
		gone.ExceptWith(sent.Keys);

		added = fresh.Count;
		stayedGone = gone.Count;

		return new HeldHistory(messages, Math.Max(held.ClearedUpTo, Math.Max(0, incoming.ClearedUpTo)), memberId)
		{
			SenderNames = held.SenderNames,
			SenderNamesFetchedAt = held.SenderNamesFetchedAt,
			SentClearedUpTo = Math.Max(held.SentClearedUpTo, Math.Max(0, incoming.SentClearedUpTo)),
			PolledUpTo = Math.Max(held.PolledUpTo, Math.Max(0, incoming.PolledUpTo)),
			Sent = sent,
			Deleted = deleted,
		};
	}

	/// <summary>
	/// One message held on both sides: this phone's copy, knowing what either
	/// side knows. Read on either is read, and an acknowledgement either side
	/// had accepted does not need making again.
	/// </summary>
	private static LinkMessage Joined(LinkMessage existing, LinkMessage incoming) => existing with
	{
		ReadAt = existing.IsRead ? existing.ReadAt : incoming.ReadAt,
		Acknowledged = existing.Acknowledged || incoming.Acknowledged,
	};

	/// <summary>
	/// One sent copy held on both sides. The counts only ever rise, as
	/// <see cref="SentMessage.With"/> has it, whichever side saw them last.
	/// </summary>
	private static SentMessage Joined(SentMessage existing, SentMessage incoming)
	{
		var counted = existing.With(new MessageReceipt(incoming.Id, incoming.Recipients, incoming.Received, incoming.Read));

		return existing.ReplyToId != 0 ? counted : counted with { ReplyToId = incoming.ReplyToId };
	}
}
