using System.Globalization;
using System.Text.Json;

namespace TheBleedingDeacons.Intergroup.Link.Models;

/// <summary>
/// One message, as this handset holds it.
///
/// <para>Built from an opened envelope, never from anything readable on
/// the wire — see <see cref="MessageEnvelope"/>. A push carries the
/// same fields as a poll, so <see cref="FromPayload"/> is the only place
/// that knows the shape and both routes go through it.</para>
/// </summary>
public sealed record LinkMessage
{
	public required long Id { get; init; }

	public string Uuid { get; init; } = string.Empty;

	public string Subject { get; init; } = string.Empty;

	public string Body { get; init; } = string.Empty;

	/// <summary>
	/// Who sent it, as they are willing to be known in the fellowship.
	///
	/// <para>Fellowship sends Unity's anonymous name, not a legal one, and
	/// never an email address. A message list is read over shoulders.</para>
	/// </summary>
	public string Sender { get; init; } = string.Empty;

	/// <summary>
	/// Who sent it, as the opaque Unity member id the directory hands out,
	/// or 0.
	///
	/// <para>What a reply is addressed back to. <see cref="Sender"/> cannot
	/// be: an intergroup has more than one Dave B. 0 for a message composed
	/// in WordPress admin, which has no member behind it, and for anything
	/// held from before Fellowship began sending it.</para>
	/// </summary>
	public long SenderId { get; init; }

	/// <summary>Unix seconds, as the server recorded it.</summary>
	public long CreatedAt { get; init; }

	/// <summary>The message this one answers, or 0.</summary>
	public long ReplyToId { get; init; }

	/// <summary>
	/// When this member read it, or null.
	///
	/// <para>Read state is the member's rather than the handset's — the
	/// server keeps one row per member — so a message read on a phone
	/// arrives already read on the same member's tablet.</para>
	/// </summary>
	public long? ReadAt { get; init; }

	public bool IsRead => ReadAt is > 0;

	/// <summary>
	/// Whether Fellowship has been told this phone has the message, so its
	/// sender can be shown it arrived.
	///
	/// <para>Never in the payload: it is this handset's own bookkeeping,
	/// kept in the history beside the message and set by a sync once the
	/// server has accepted the acknowledgement. Until then every sync
	/// tries again — a push handler has no session to report with, and
	/// the message it stored is never fetched a second time, so the sync
	/// behind it is the only thing that can.</para>
	/// </summary>
	public bool Acknowledged { get; init; }

	public DateTimeOffset Sent => DateTimeOffset.FromUnixTimeSeconds(CreatedAt);

	/// <summary>
	/// <see cref="Sent"/> on this phone's clock, which is what a screen
	/// shows.
	///
	/// <para><see cref="Sent"/> is UTC, and the list used to format it
	/// directly — so in British Summer Time a message sent at half past
	/// midnight was filed under the day before, and any time shown beside
	/// it would have been an hour out.</para>
	/// </summary>
	public DateTimeOffset SentLocal => Sent.ToLocalTime();

	/// <summary>
	/// Read a message out of an opened envelope, or null if the envelope
	/// did not contain one.
	///
	/// <para>An id is the one field with no sensible default: everything
	/// else can be missing and leave a message that is merely thin, but a
	/// message with no id cannot be marked read, replied to, or
	/// de-duplicated against the copy that arrives on the next poll.</para>
	/// </summary>
	public static LinkMessage? FromPayload(IReadOnlyDictionary<string, JsonElement> payload)
	{
		ArgumentNullException.ThrowIfNull(payload);

		var id = Number(payload, "id");
		if (id <= 0)
		{
			return null;
		}

		var readAt = Number(payload, "read_at");

		return new LinkMessage
		{
			Id = id,
			Uuid = Text(payload, "uuid"),
			Subject = Text(payload, "subject"),
			Body = Text(payload, "body"),
			Sender = Text(payload, "sender"),
			SenderId = Number(payload, "sender_id"),
			CreatedAt = Number(payload, "created_at"),
			ReplyToId = Number(payload, "reply_to"),
			ReadAt = readAt > 0 ? readAt : null,
		};
	}

	/// <summary>
	/// What stands in for a message that was pushed, was too big for the push, and had
	/// gone from the server by the time this phone asked for it.
	///
	/// <para>Already acknowledged, so its sender isn't told it arrived.</para>
	/// </summary>
	/// <param name="id">The message's id, which also says when it was sent.</param>
	/// <param name="senderId">Who the push said sent it.</param>
	public static LinkMessage Unavailable(long id, long senderId) => new()
	{
		Id = id,
		Subject = "Message unavailable",
		Body = "This message is no longer available.",
		SenderId = senderId,
		CreatedAt = id / 1024 / 1000,
		Acknowledged = true,
	};

	private static string Text(IReadOnlyDictionary<string, JsonElement> payload, string key)
	{
		if (!payload.TryGetValue(key, out var value))
		{
			return string.Empty;
		}

		return value.ValueKind switch
		{
			JsonValueKind.String => value.GetString() ?? string.Empty,
			JsonValueKind.Number => value.ToString(),
			_ => string.Empty,
		};
	}

	/// <summary>
	/// Read a number that may have been encoded either way.
	///
	/// <para>PHP's <c>wp_json_encode</c> writes an int as a number, but
	/// the values that reach the payload have passed through arrays where
	/// a stringly-typed one is easy to introduce and impossible to notice
	/// — every FCM data value is a string, for instance. Accepting both
	/// costs four lines and removes a class of bug that would show up as
	/// a message with id 0.</para>
	/// </summary>
	private static long Number(IReadOnlyDictionary<string, JsonElement> payload, string key)
	{
		if (!payload.TryGetValue(key, out var value))
		{
			return 0;
		}

		if (value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var number))
		{
			return number;
		}

		if (value.ValueKind == JsonValueKind.String
			&& long.TryParse(value.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
		{
			return parsed;
		}

		return 0;
	}
}
