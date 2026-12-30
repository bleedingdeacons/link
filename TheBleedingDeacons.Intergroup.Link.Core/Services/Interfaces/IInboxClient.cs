using System.Globalization;
using TheBleedingDeacons.Intergroup.Link.Models;
using TheBleedingDeacons.Principle;

namespace TheBleedingDeacons.Intergroup.Link.Services.Interfaces;

/// <summary>
/// Collecting what was sent to this phone, and saying what became of it here: received, read,
/// or unreadable because this phone's key has gone.
/// </summary>
public interface IInboxClient
{
	/// <summary>
	/// One page of messages above <paramref name="sinceId"/>, oldest first,
	/// still sealed. Opening them is the caller's job — see
	/// <see cref="MessageEnvelope"/> — because only the caller has the keys.
	/// </summary>
	Task<InboxPage> FetchInboxAsync(string token, long sinceId, CancellationToken cancellationToken = default);

	/// <summary>One message by its id, for a push too big to carry it.</summary>
	Task<InboxMessage> FetchMessageAsync(string token, long messageId, CancellationToken cancellationToken = default);

	Task<bool> MarkReadAsync(string token, long messageId, CancellationToken cancellationToken = default);

	/// <summary>
	/// Tell the server this handset has opened these messages, so their
	/// senders can be shown they arrived.
	///
	/// <para>True when the server accepted it. Ids that were never
	/// addressed to this member are accepted and ignored, so true says
	/// nothing about whether any of them were.</para>
	/// </summary>
	Task<bool> MarkReceivedAsync(string token, IReadOnlyCollection<long> messageIds, CancellationToken cancellationToken = default);

	/// <summary>
	/// Report that this handset cannot open its messages.
	///
	/// <para>Has to be reported rather than inferred: from the server a
	/// handset with a lost private key looks perfectly healthy right up
	/// until a message it cannot read.</para>
	/// </summary>
	Task<bool> ReportKeyFaultAsync(string token, CancellationToken cancellationToken = default);
}

/// <summary>One sealed message, as the server sends it.</summary>
public sealed record SealedMessage
{
	/// <summary>
	/// The message's id. Outside the seal, which lets a handset page its poll
	/// without opening anything.
	/// </summary>
	public required long Id { get; init; }

	/// <summary>
	/// The envelope, or null for a push too big to carry it, which has to be
	/// fetched. See <see cref="IInboxClient.FetchMessageAsync"/>.
	/// </summary>
	public required Envelope? Envelope { get; init; }

	/// <summary>
	/// Who the server says sent it.
	///
	/// <para>The sender's phone writes the sealed payload, so what is inside is only
	/// their word. The server sets this from the sender's sign-in, and a message that
	/// disagrees with it does not open.</para>
	/// </summary>
	public required long SenderMemberId { get; init; }

	/// <summary>
	/// The message a push carried or pointed to, or null when the push was something
	/// else. Its id and sender are checked against what is sealed.
	/// </summary>
	/// <param name="data">The push's fields.</param>
	public static SealedMessage? FromPush(IReadOnlyDictionary<string, string> data)
	{
		ArgumentNullException.ThrowIfNull(data);

		if (Number(data, "v") != Envelope.Version || Number(data, "id") is not (> 0 and var id) || Number(data, "s") is not { } sender)
		{
			return null;
		}

		var ciphertext = data.GetValueOrDefault("c");
		var payload = data.GetValueOrDefault("p");

		return new SealedMessage
		{
			Id = id,
			Envelope = string.IsNullOrEmpty(ciphertext) || string.IsNullOrEmpty(payload)
				? null
				: new Envelope(Envelope.Version, ciphertext, payload),
			SenderMemberId = sender,
		};
	}

	private static long? Number(IReadOnlyDictionary<string, string> data, string key) =>
		long.TryParse(data.GetValueOrDefault(key), NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : null;
}

/// <summary>What asking for one message answered.</summary>
public sealed record InboxMessage
{
	/// <summary>The message, or null when there isn't one to open.</summary>
	public SealedMessage? Message { get; init; }

	/// <summary>The server answered, and no longer has it. False when it couldn't be asked.</summary>
	public bool Gone { get; init; }
}

/// <summary>One page of the inbox.</summary>
public sealed record InboxPage
{
	public IReadOnlyList<SealedMessage> Messages { get; init; } = [];

	/// <summary>How many of this member's messages are unread, per the server.</summary>
	public int Unread { get; init; }

	/// <summary>
	/// Whether another page is waiting above this one.
	///
	/// <para>False from a Fellowship older than 2026-10-03, which never
	/// says. A handset talking to one collects a page per sync rather than
	/// all of them in one, which is slower and loses nothing.</para>
	/// </summary>
	public bool More { get; init; }

	/// <summary>
	/// False when the fetch did not happen — offline, a 401, a 500.
	///
	/// <para>Distinct from an empty page, which is the ordinary answer to
	/// "anything new?" and must not be mistaken for a failure. A caller
	/// that conflated them would clear its unread badge every time the
	/// network dropped.</para>
	/// </summary>
	public bool Succeeded { get; init; } = true;

	/// <summary>
	/// Which refusal it was, when it was one.
	///
	/// <para>The bool above says a fetch did not happen; this says whether
	/// the handset should try again in twenty seconds or stop and ask its
	/// member to sign in. Those are opposite responses and they used to be
	/// the same value.</para>
	/// </summary>
	public FellowshipFailure Failure { get; init; } = FellowshipFailure.None;

	/// <summary>A fetch that never reached the server.</summary>
	public static InboxPage Failed { get; } =
		new() { Succeeded = false, Failure = FellowshipFailure.Network };

	/// <summary>A fetch the server answered, and refused.</summary>
	public static InboxPage Refused(FellowshipFailure failure) =>
		new() { Succeeded = false, Failure = failure };
}
