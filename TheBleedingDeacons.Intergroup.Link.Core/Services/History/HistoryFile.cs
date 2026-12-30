using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using TheBleedingDeacons.Intergroup.Link.Models;
using TheBleedingDeacons.Intergroup.Link.Services.Interfaces;

namespace TheBleedingDeacons.Intergroup.Link.Services;

/// <summary>
/// The history as it sits on the phone: one encrypted JSON file, read and written whole.
/// What the history means is <see cref="HeldHistory"/>'s business, not this one's.
///
/// <para><b>One file rather than a database.</b> This holds a few hundred
/// short messages at most and is read whole every time it is read at all
/// — there is no query here that a SQLite dependency would make faster,
/// and there is a real cost to the alternative: a database file is
/// awkward to encrypt as a unit, and the point of this class is that what
/// sits on the flash is unreadable.</para>
///
/// <para><b>Encrypted at rest, with the same envelope as everything
/// else.</b> AES-256-GCM, 12-byte nonce, 16-byte tag. The key comes from
/// the platform's secure storage and is passed in, so this class has no
/// opinion about where it lives and a test can hand it 32 bytes.</para>
///
/// <para><b>Corruption reads as "no history", never as an error.</b> A
/// file that will not decrypt — a changed key, a half-written file after
/// a battery pull — must not stop the app opening. The member loses a
/// local cache that the server can mostly refill, which is a far better
/// outcome than a messaging app that will not start.</para>
///
/// <para>It does no locking. <see cref="JsonMessageHistory"/> lets one caller in at a
/// time, from its read to its write.</para>
/// </summary>
internal sealed class HistoryFile(string path, byte[] key)
{
	public const int KeyBytes = 32;

	private const int NonceBytes = 12;
	private const int TagBytes = 16;

	private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

	private readonly string _path = path;
	private readonly byte[] _key = key;

	public async Task<HeldHistory> ReadAsync(CancellationToken cancellationToken)
	{
		if (!File.Exists(_path))
		{
			return HeldHistory.Nothing();
		}

		byte[] packed;

		try
		{
			packed = await File.ReadAllBytesAsync(_path, cancellationToken).ConfigureAwait(false);
		}
		catch (Exception e) when (e is IOException or UnauthorizedAccessException)
		{
			return HeldHistory.Nothing();
		}

		if (packed.Length <= NonceBytes + TagBytes)
		{
			return HeldHistory.Nothing();
		}

		var plaintext = new byte[packed.Length - NonceBytes - TagBytes];

		try
		{
			using var gcm = new AesGcm(_key, TagBytes);
			gcm.Decrypt(
				packed.AsSpan(0, NonceBytes),
				packed.AsSpan(NonceBytes + TagBytes),
				packed.AsSpan(NonceBytes, TagBytes),
				plaintext);
		}
		catch (CryptographicException)
		{
			// A changed key, or a file that was half-written. Reads as no
			// history rather than as an error — see the class remarks.
			return HeldHistory.Nothing();
		}

		try
		{
			return Parse(plaintext);
		}
		catch (Exception e) when (e is JsonException or ArgumentException)
		{
			// ArgumentException covers a duplicate id in a file written by
			// something that did not go through SaveAsync.
			return HeldHistory.Nothing();
		}
	}

	/// <summary>
	/// Write the file. Answers whether it was written, which only a merge
	/// asks: a member told their backup was restored has to be able to
	/// believe it.
	/// </summary>
	public async Task<bool> WriteAsync(HeldHistory held, CancellationToken cancellationToken)
	{
		var stored = new StoredHistory
		{
			ClearedUpTo = held.ClearedUpTo,
			SentClearedUpTo = held.SentClearedUpTo,
			PolledUpTo = held.PolledUpTo,
			MemberId = held.MemberId,
			SenderNames = held.SenderNames.Count > 0 ? new Dictionary<long, string>(held.SenderNames) : null,
			SenderNamesFetchedAt = held.SenderNamesFetchedAt,
			Messages = held.Messages.Values.OrderByDescending(m => m.Id).ToList(),
			Sent = held.Sent.Values.OrderByDescending(m => m.Id).ToList(),
			Deleted = held.Deleted.OrderByDescending(d => d.Key).Select(d => new DeletedMessage(d.Key, d.Value)).ToList(),
		};

		var json = JsonSerializer.SerializeToUtf8Bytes(stored, JsonOptions);

		var nonce = RandomNumberGenerator.GetBytes(NonceBytes);
		var ciphertext = new byte[json.Length];
		var tag = new byte[TagBytes];

		using (var gcm = new AesGcm(_key, TagBytes))
		{
			// A fresh nonce every write. GCM fails catastrophically on a
			// repeated key/nonce pair, and this file is rewritten every
			// time a message arrives.
			gcm.Encrypt(nonce, json, ciphertext, tag);
		}

		var packed = new byte[NonceBytes + TagBytes + ciphertext.Length];
		nonce.CopyTo(packed, 0);
		tag.CopyTo(packed, NonceBytes);
		ciphertext.CopyTo(packed, NonceBytes + TagBytes);

		var directory = Path.GetDirectoryName(_path);
		if (!string.IsNullOrEmpty(directory))
		{
			Directory.CreateDirectory(directory);
		}

		try
		{
			// Written beside the target and moved into place, so a process
			// killed mid-write leaves the previous history intact rather
			// than a truncated file that reads as no history at all.
			var temporary = _path + ".tmp";

			await File.WriteAllBytesAsync(temporary, packed, cancellationToken).ConfigureAwait(false);
			File.Move(temporary, _path, overwrite: true);

			return true;
		}
		catch (Exception e) when (e is IOException or UnauthorizedAccessException)
		{
			// The history is a convenience, not the record. Losing a write
			// costs the member a message that the next poll will fetch
			// again; throwing here would take a push handler down with it.
			return false;
		}
	}

	/// <summary>Delete the file, if there is one.</summary>
	public void Delete()
	{
		if (File.Exists(_path))
		{
			File.Delete(_path);
		}
	}

	/// <summary>
	/// Read either shape of file: the object written since clearing
	/// learned to leave a mark, or the bare array written before it.
	/// </summary>
	/// <remarks>
	/// Told apart by the first character rather than by trying one and
	/// catching the failure, because a <see cref="JsonException"/> here is
	/// indistinguishable from a corrupt file — and this class answers
	/// corruption by returning nothing, which would silently discard the
	/// history of every handset upgrading from an older build.
	/// </remarks>
	private static HeldHistory Parse(ReadOnlySpan<byte> plaintext)
	{
		var start = 0;
		while (start < plaintext.Length && char.IsWhiteSpace((char)plaintext[start]))
		{
			start++;
		}

		if (start < plaintext.Length && plaintext[start] == (byte)'[')
		{
			var legacy = JsonSerializer.Deserialize<List<LinkMessage>>(plaintext, JsonOptions);

			return legacy is null
				? HeldHistory.Nothing()
				: new HeldHistory(legacy.Where(m => m.Id > 0).ToDictionary(m => m.Id), 0);
		}

		var stored = JsonSerializer.Deserialize<StoredHistory>(plaintext, JsonOptions);

		return stored is null
			? HeldHistory.Nothing()
			: new HeldHistory(
				stored.Messages.Where(m => m.Id > 0).ToDictionary(m => m.Id),
				Math.Max(0, stored.ClearedUpTo),
				Math.Max(0, stored.MemberId))
			{
				PolledUpTo = Math.Max(0, stored.PolledUpTo),
				SentClearedUpTo = Math.Max(0, stored.SentClearedUpTo),
				SenderNames = stored.SenderNames ?? [],
				SenderNamesFetchedAt = stored.SenderNamesFetchedAt,
				Sent = stored.Sent.Where(m => m.Id > 0).ToDictionary(m => m.Id),
				Deleted = stored.Deleted.Where(d => d.Id > 0).ToDictionary(d => d.Id, d => d.ReplyToId),
			};
	}

	/// <summary>
	/// The file's shape on disk, inside the encrypted envelope.
	/// </summary>
	/// <remarks>
	/// Before clearing left a mark this was a bare array of messages, and
	/// files in that shape are still out there on handsets — see
	/// <see cref="Parse"/>, which reads both. Nothing writes the old shape
	/// any more, so a handset converts itself the first time it saves.
	/// </remarks>
	private sealed class StoredHistory
	{
		public long ClearedUpTo { get; set; }

		/// <summary>
		/// How far a clear reached among sent copies. Absent from every file
		/// written before backups, which reads as 0. Nothing can have been
		/// backed up before then, so no backup can bring back what those
		/// clears removed. Left out while it is 0, so a cleared file stays
		/// as small as it was.
		/// </summary>
		[JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
		public long SentClearedUpTo { get; set; }

		/// <summary>
		/// The highest id a poll has collected. Absent from every file
		/// written before 2026-10-03, which reads as 0 — see
		/// <see cref="HeldHistory.PollFrom"/>.
		/// </summary>
		public long PolledUpTo { get; set; }

		/// <summary>
		/// The member these messages belong to, or 0 on a file written
		/// before anybody recorded one. Zero reads as "somebody else" —
		/// see <see cref="IHistoryOwner.AdoptAsync"/>.
		/// </summary>
		public long MemberId { get; set; }

		/// <summary>
		/// What the directory last said each sender is called. Here so the names are
		/// encrypted with the rest, and absent from every older file, which reads as none.
		/// </summary>
		[JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
		public Dictionary<long, string>? SenderNames { get; set; }

		[JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
		public long SenderNamesFetchedAt { get; set; }

		public List<LinkMessage> Messages { get; set; } = [];

		/// <summary>
		/// Messages sent from this phone. Absent from every file written
		/// before receipts, which reads as none sent.
		/// </summary>
		public List<SentMessage> Sent { get; set; } = [];

		/// <summary>
		/// What is left of messages deleted one at a time. Absent from
		/// every file written before that was possible, which reads as
		/// none deleted.
		/// </summary>
		public List<DeletedMessage> Deleted { get; set; } = [];
	}
}
