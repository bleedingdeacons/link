using System.Security.Cryptography;
using TheBleedingDeacons.Intergroup.Link.Models;
using TheBleedingDeacons.Intergroup.Link.Services.Interfaces;

namespace TheBleedingDeacons.Intergroup.Link.Services;

/// <summary>
/// The on-device message history.
///
/// <para>Three parts, under <c>Services/History</c>: <see cref="HistoryFile"/> is the
/// encrypted file, <see cref="HeldHistory"/> is the rules for what happens to what is in
/// it, and <see cref="HistoryMerging"/> is those for restoring a backup. This reads,
/// applies a rule and writes, one caller at a time.</para>
///
/// <para>That is serialised through a semaphore because a push
/// handler and the foreground poll can both save at once, and the loser
/// of that race would otherwise truncate the file.</para>
/// </summary>
public sealed class JsonMessageHistory : IMessageHistory, IDisposable
{
	private readonly HistoryFile _file;
	private readonly SemaphoreSlim _gate = new(1, 1);

	/// <param name="path">The file to keep. Its directory is created if it does not exist.</param>
	/// <param name="key">32 bytes from the platform's secure storage.</param>
	public JsonMessageHistory(string path, byte[] key)
	{
		ArgumentException.ThrowIfNullOrEmpty(path);
		ArgumentNullException.ThrowIfNull(key);

		if (key.Length != HistoryFile.KeyBytes)
		{
			// A wrong-length key is a wiring mistake in the app, not a
			// runtime condition — and a history silently written under a
			// truncated key would be the kind of thing nobody notices
			// until it matters.
			throw new ArgumentException($"The history key must be {HistoryFile.KeyBytes} bytes.", nameof(key));
		}

		_file = new HistoryFile(path, key);
	}

	public async Task<IReadOnlyList<LinkMessage>> AllAsync(CancellationToken cancellationToken = default) =>
		(await ReadAsync(cancellationToken).ConfigureAwait(false)).MessagesNewestFirst();

	public async Task SaveAsync(IEnumerable<LinkMessage> messages, CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(messages);

		var incoming = messages.Where(m => m.Id > 0).ToList();
		if (incoming.Count == 0)
		{
			return;
		}

		await ChangeAsync(held => held.WithMessages(incoming), cancellationToken).ConfigureAwait(false);
	}

	/// <inheritdoc />
	public async Task<long> PollFromAsync(CancellationToken cancellationToken = default) =>
		(await ReadAsync(cancellationToken).ConfigureAwait(false)).PollFrom;

	/// <inheritdoc />
	public Task MarkPolledAsync(long messageId, CancellationToken cancellationToken = default) =>
		ChangeAsync(held => held.PolledTo(messageId), cancellationToken);

	public Task MarkReadAsync(long messageId, CancellationToken cancellationToken = default) =>
		ChangeAsync(held => held.WithRead(messageId, DateTimeOffset.UtcNow.ToUnixTimeSeconds()), cancellationToken);

	public Task MarkAcknowledgedAsync(IEnumerable<long> messageIds, CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(messageIds);

		return ChangeAsync(held => held.WithAcknowledged(messageIds), cancellationToken);
	}

	public async Task<IReadOnlyList<SentMessage>> SentAsync(CancellationToken cancellationToken = default) =>
		(await ReadAsync(cancellationToken).ConfigureAwait(false)).SentNewestFirst();

	public async Task SaveSentAsync(SentMessage message, CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(message);

		if (message.Id <= 0)
		{
			return;
		}

		await ChangeAsync(held => held.WithSent(message), cancellationToken).ConfigureAwait(false);
	}

	public async Task<IReadOnlyList<long>> ApplyReceiptsAsync(IEnumerable<MessageReceipt> receipts, CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(receipts);

		IReadOnlyList<long> changed = [];

		await ChangeAsync(held => held.WithReceipts(receipts, out changed), cancellationToken).ConfigureAwait(false);

		return changed;
	}

	/// <inheritdoc />
	public Task DeleteAsync(long messageId, CancellationToken cancellationToken = default) =>
		ChangeAsync(held => held.Without(messageId), cancellationToken);

	/// <inheritdoc />
	public async Task<IReadOnlyList<DeletedMessage>> DeletedAsync(CancellationToken cancellationToken = default) =>
		(await ReadAsync(cancellationToken).ConfigureAwait(false)).DeletedNewestFirst();

	/// <summary>
	/// Empty the store, and mark how far it had got.
	///
	/// <para>This clears the handset's copies and nothing else. It does
	/// not unsend anything, other people still have theirs, and the
	/// intergroup's own record is untouched — which is why the screen
	/// offering this says so rather than implying otherwise.</para>
	///
	/// <para><b>The file is rewritten, not deleted</b>, and that is the
	/// point. A poll asks for everything above where the last one got to, so
	/// deleting the file sent the next poll back to zero and the server
	/// refilled the inbox seconds later, in front of a member who had just
	/// been told it was cleared. What stays behind is a single number
	/// inside the same encrypted envelope: no message, no subject, no
	/// sender, and nothing readable off the flash.</para>
	/// </summary>
	public Task ClearAsync(CancellationToken cancellationToken = default) =>
		ChangeAsync(held => held.Cleared(), cancellationToken);

	/// <summary>
	/// Delete every message, received and sent, keeping only what the
	/// member chose to be rid of. See the interface remarks: this is for
	/// signing out, and clearing is not.
	///
	/// <para>What stays is <see cref="HeldHistory.SignedOut"/>: numbers, inside the same
	/// encrypted envelope as a clear leaves. With nothing chosen, or no owner to hold it
	/// against, there is nothing worth keeping and the file is deleted.</para>
	/// </summary>
	public async Task ResetAsync(CancellationToken cancellationToken = default)
	{
		await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);

		try
		{
			var held = await _file.ReadAsync(cancellationToken).ConfigureAwait(false);

			if (held.SignedOut() is { } left)
			{
				await _file.WriteAsync(left, cancellationToken).ConfigureAwait(false);
			}
			else
			{
				_file.Delete();
			}
		}
		catch (Exception e) when (e is IOException or UnauthorizedAccessException)
		{
			// The file is locked, or gone already. Either way there is
			// nothing useful to do and nothing worth failing the member's
			// tap over — they asked for the history to be gone, and from
			// where they are standing it is.
		}
		finally
		{
			_gate.Release();
		}
	}

	/// <inheritdoc />
	public Task AdoptAsync(long memberId, CancellationToken cancellationToken = default) =>
		ChangeAsync(held => held.AdoptedBy(memberId), cancellationToken);

	/// <inheritdoc />
	public async Task<SenderNames> SenderNamesAsync(CancellationToken cancellationToken = default)
	{
		var held = await ReadAsync(cancellationToken).ConfigureAwait(false);

		return new SenderNames(held.SenderNames, held.SenderNamesFetchedAt);
	}

	/// <inheritdoc />
	public Task RememberSenderNamesAsync(
		IReadOnlyDictionary<long, string> names,
		long fetchedAt,
		CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(names);

		return ChangeAsync(held => held.WithSenderNames(names, fetchedAt), cancellationToken);
	}

	/// <inheritdoc />
	public async Task<HistorySnapshot?> SnapshotAsync(long memberId, CancellationToken cancellationToken = default)
	{
		var held = await ReadAsync(cancellationToken).ConfigureAwait(false);

		if (!held.BelongsTo(memberId))
		{
			return null;
		}

		return new HistorySnapshot
		{
			Messages = held.MessagesNewestFirst(),
			Sent = held.SentNewestFirst(),
			Deleted = held.DeletedNewestFirst(),
			ClearedUpTo = held.ClearedUpTo,
			SentClearedUpTo = held.SentClearedUpTo,
			PolledUpTo = held.PolledUpTo,
		};
	}

	/// <inheritdoc />
	public async Task<HistoryMerge> MergeAsync(long memberId, HistorySnapshot incoming, CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(incoming);

		var outcome = new HistoryMerge(HistoryMergeOutcome.OtherMember);

		var written = await ChangeAsync(
			held =>
			{
				if (!held.BelongsTo(memberId))
				{
					return held;
				}

				var merged = HistoryMerging.Merge(memberId, held, incoming, out var added, out var stayedGone);
				outcome = new HistoryMerge(HistoryMergeOutcome.Merged, added, stayedGone);

				return merged;
			},
			cancellationToken).ConfigureAwait(false);

		return written ? outcome : new HistoryMerge(HistoryMergeOutcome.NotWritten);
	}

	public void Dispose() => _gate.Dispose();

	/// <summary>
	/// Turn a stored base64 key into bytes, generating a new one if there
	/// is nothing usable to turn.
	///
	/// <para>Lives here rather than in the app so the rule about what
	/// counts as usable is written once, next to the code that depends on
	/// it. A regenerated key means the existing history will not decrypt
	/// and reads as empty — which is correct: without the old key it is
	/// unreadable bytes, and the alternative is refusing to start.</para>
	/// </summary>
	public static byte[] KeyFrom(string? stored, out string toStore)
	{
		if (!string.IsNullOrEmpty(stored))
		{
			var buffer = new byte[((stored.Length * 3) + 3) / 4];

			if (Convert.TryFromBase64String(stored, buffer, out var written) && written == HistoryFile.KeyBytes)
			{
				toStore = stored;
				return buffer[..written];
			}
		}

		var fresh = RandomNumberGenerator.GetBytes(HistoryFile.KeyBytes);
		toStore = Convert.ToBase64String(fresh);

		return fresh;
	}

	private async Task<HeldHistory> ReadAsync(CancellationToken cancellationToken)
	{
		await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);

		try
		{
			return await _file.ReadAsync(cancellationToken).ConfigureAwait(false);
		}
		finally
		{
			_gate.Release();
		}
	}

	/// <summary>
	/// Read, apply a rule and write what it answers, with nobody else in between. False
	/// only when there was something to write and it could not be written.
	/// </summary>
	private async Task<bool> ChangeAsync(Func<HeldHistory, HeldHistory> rule, CancellationToken cancellationToken)
	{
		await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);

		try
		{
			var held = await _file.ReadAsync(cancellationToken).ConfigureAwait(false);
			var next = rule(held);

			return ReferenceEquals(next, held)
				|| await _file.WriteAsync(next, cancellationToken).ConfigureAwait(false);
		}
		finally
		{
			_gate.Release();
		}
	}
}
