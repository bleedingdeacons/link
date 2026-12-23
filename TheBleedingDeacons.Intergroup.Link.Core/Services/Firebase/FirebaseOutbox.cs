using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using Serilog;
using TheBleedingDeacons.Intergroup.Link.Models;
using TheBleedingDeacons.Intergroup.Link.Services.Interfaces;
using TheBleedingDeacons.Principle;
using TheBleedingDeacons.Principle.Keys;

namespace TheBleedingDeacons.Intergroup.Link.Services;

/// <summary>
/// Sending: who a message reaches, sealing it to each of their phones, and how far it has got.
/// </summary>
internal sealed class FirebaseOutbox(FirebaseRequests requests, ISiteClient site, FirebaseDirectory directory) : IOutboxClient
{
	/// <summary>The most the server takes for one device: <c>c</c> and <c>p</c> together.</summary>
	internal const int MaxEnvelopeLength = 64 * 1024;

	private const string TooLong = "That message is too long to send. Please shorten it.";

	/// <summary>A send tries twice, because a phone enrolling in between makes the first one stale.</summary>
	private const int SendAttempts = 2;

	private const string NotReached = "Could not reach the intergroup. The message has not been sent.";

	private readonly FirebaseRequests _requests = requests;
	private readonly FirebaseIdentity _identity = requests.Identity;
	private readonly FirebaseConfiguration _firebase = requests.Configuration;
	private readonly ISiteClient _site = site;
	private readonly FirebaseDirectory _directory = directory;

	/// <summary>
	/// Ask who a message reaches, seal it to each of their devices, and hand the
	/// envelopes back.
	///
	/// <para>The server's id goes inside the seal, so a push can be opened by the
	/// same code as a poll. <c>created_at</c> is read from that id rather than this
	/// phone's clock, which could be wrong. It is still only the sender's word,
	/// as is the name; see <see cref="MessageService"/> for what a recipient
	/// checks.</para>
	/// </summary>
	public async Task<SendResult> SendAsync(string token, SendRequest request, CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(request);

		var (user, _) = await _identity.CurrentAsync(token, cancellationToken).ConfigureAwait(false);
		if (user is null)
		{
			return SendResult.Failed(NotReached);
		}

		var senderName = await _directory.OwnNameAsync(token, cancellationToken).ConfigureAwait(false);
		if (senderName is null)
		{
			return SendResult.Failed(NotReached);
		}

		var result = SendResult.Failed(NotReached);

		for (var attempt = 0; attempt < SendAttempts; attempt++)
		{
			// Asked afresh on every attempt: a stale audience means who it reaches has
			// changed, and the site has to vouch for the audience as it is now.
			var attestation = await _site.AttestAudienceAsync(user.IdToken, request, cancellationToken).ConfigureAwait(false);
			if (!attestation.Succeeded)
			{
				return SendResult.Failed(attestation.Arrived ? attestation.Error : NotReached);
			}

			var asked = Audience(request);
			asked["attestation"] = attestation.Token;

			var resolved = await _requests.CallAsync("resolveAudience", user.IdToken, asked, cancellationToken).ConfigureAwait(false);
			if (!resolved.Succeeded)
			{
				return SendResult.Failed(resolved.Words(resolved.Arrived ? "The message could not be sent." : NotReached));
			}

			var id = FirebaseHttp.Number(resolved.Result, "id");
			var devices = Devices(resolved.Result);

			if (id <= 0 || devices.Count == 0)
			{
				return SendResult.Failed("None of those members have Link yet.");
			}

			var payload = Payload(request, id, user.MemberId, senderName);
			var envelopes = SealAll(payload, devices);

			if (envelopes.Refusal.Length > 0)
			{
				return SendResult.Failed(envelopes.Refusal);
			}

			var data = Audience(request);
			data["id"] = id;
			data["envelopes"] = envelopes.Sealed;
			data["attestation"] = attestation.Token;

			var sent = await _requests.CallAsync("sendMessage", user.IdToken, data, cancellationToken).ConfigureAwait(false);

			if (sent.Succeeded)
			{
				return new SendResult
				{
					MessageId = FirebaseHttp.Number(sent.Result, "id"),
					Recipients = (int)FirebaseHttp.Number(sent.Result, "reachable"),
					Addressed = (int)FirebaseHttp.Number(sent.Result, "members"),
					CreatedAt = FirebaseHttp.Number(sent.Result, "createdAt"),
				};
			}

			result = SendResult.Failed(sent.Words(sent.Arrived ? "The message could not be sent." : NotReached));

			if (sent.Reason != "fellowship_stale_audience")
			{
				return result;
			}
		}

		return result;
	}

	public async Task<IReadOnlyList<MessageReceipt>?> FetchReceiptsAsync(
		string token,
		IReadOnlyCollection<long> messageIds,
		CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(messageIds);

		// A phone from before the move still holds messages it sent through Fellowship.
		// Firestore has never heard of those, and they would break the query below,
		// because it sorts ids as text and a short id sorts after a long one.
		var ours = messageIds.Where(id => id >= LinkMessageIds.FirstFirebaseId).ToList();

		if (ours.Count == 0)
		{
			return [];
		}

		var (user, _) = await _identity.CurrentAsync(token, cancellationToken).ConfigureAwait(false);
		if (user is null)
		{
			return null;
		}

		// A query rather than asking for each id. The rules read a document to
		// decide, so asking for one already swept is refused, and in a batch that
		// would lose the answers for all the others too.
		var (rows, _) = await _requests.QueryAsync(
			$"{_firebase.Documents}:runQuery",
			user,
			SentSinceQuery(user.MemberId, ours.Min()),
			cancellationToken).ConfigureAwait(false);

		if (rows is null)
		{
			return null;
		}

		var asked = ours.ToHashSet();
		var receipts = new List<MessageReceipt>();

		foreach (var fields in rows)
		{
			var id = FirestoreValue.IdOf(fields);
			if (asked.Contains(id))
			{
				receipts.Add(new MessageReceipt(
					id,
					(int)FirestoreValue.Integer(fields, "recipientCount"),
					(int)FirestoreValue.Integer(fields, "receivedCount"),
					(int)FirestoreValue.Integer(fields, "readCount")));
			}
		}

		return receipts;
	}

	private static Dictionary<string, object> Audience(SendRequest request)
	{
		var audience = new Dictionary<string, object>(StringComparer.Ordinal);

		if (request.MemberIds.Count > 0)
		{
			audience["memberIds"] = request.MemberIds;
		}

		if (request.Committees.Count > 0)
		{
			audience["committees"] = request.Committees;
		}

		if (request.AllGsrs)
		{
			audience["gsrs"] = true;
		}

		return audience;
	}

	private static Dictionary<string, object> Payload(SendRequest request, long id, long senderId, string senderName) =>
		new(StringComparer.Ordinal)
		{
			["id"] = id,
			["uuid"] = Guid.NewGuid().ToString(),
			["subject"] = request.Subject,
			["body"] = request.Body,
			["sender"] = senderName,
			["sender_id"] = senderId,
			["created_at"] = id / 1024 / 1000,
			["reply_to"] = request.ReplyToId,
			["read_at"] = 0,
		};

	private static List<(string DeviceId, string PublicKey)> Devices(JsonElement resolved)
	{
		var devices = new List<(string, string)>();

		if (resolved.ValueKind == JsonValueKind.Object
			&& resolved.TryGetProperty("devices", out var array)
			&& array.ValueKind == JsonValueKind.Array)
		{
			foreach (var device in array.EnumerateArray())
			{
				devices.Add((FirebaseHttp.Text(device, "deviceId"), FirebaseHttp.Text(device, "kemPublicKey")));
			}
		}

		return devices;
	}

	private static (List<Dictionary<string, object>> Sealed, string Refusal) SealAll(
		Dictionary<string, object> payload,
		List<(string DeviceId, string PublicKey)> devices)
	{
		var envelopes = new List<Dictionary<string, object>>(devices.Count);

		foreach (var (deviceId, publicKey) in devices)
		{
			Envelope envelope;

			try
			{
				if (!XWingPublicKey.TryParse(publicKey, out var key))
				{
					throw new CryptographicException("That isn't an X-Wing public key.");
				}

				envelope = MessageEnvelope.Seal(payload, key);
			}
			catch (CryptographicException e)
			{
				// The server requires an envelope for every device, so one it holds
				// a bad key for stops the send. It checks keys at enrolment, so
				// this shouldn't happen, and it says nothing about who that was.
				Log.Error(e, "A device's public key could not be used; the message was not sent");

				return (envelopes, "The message could not be sent.");
			}
			catch (ArgumentException)
			{
				return (envelopes, TooLong);
			}

			if (envelope.C.Length + envelope.P.Length > MaxEnvelopeLength)
			{
				return (envelopes, TooLong);
			}

			envelopes.Add(new Dictionary<string, object>(StringComparer.Ordinal)
			{
				["deviceId"] = deviceId,
				["v"] = envelope.V,
				["c"] = envelope.C,
				["p"] = envelope.P,
			});
		}

		return (envelopes, string.Empty);
	}

	/// <summary>
	/// This member's sent messages from the oldest asked about.
	///
	/// <para>Ids have the same number of digits until long after anyone here will
	/// care, so sorting them by name is sorting them by age. An equality with a
	/// range on the name needs no index beyond the automatic ones.</para>
	/// </summary>
	private Dictionary<string, object> SentSinceQuery(long memberId, long oldest) => new(StringComparer.Ordinal)
	{
		["from"] = new[] { new Dictionary<string, object>(StringComparer.Ordinal) { ["collectionId"] = "messages" } },
		["where"] = new Dictionary<string, object>(StringComparer.Ordinal)
		{
			["compositeFilter"] = new Dictionary<string, object>(StringComparer.Ordinal)
			{
				["op"] = "AND",
				["filters"] = new[]
				{
					FirestoreValue.Filter("senderMemberId", "EQUAL", FirestoreValue.Integer(memberId)),
					FirestoreValue.Filter(
						"__name__",
						"GREATER_THAN_OR_EQUAL",
						new Dictionary<string, object>(StringComparer.Ordinal)
						{
							["referenceValue"] = _firebase.DocumentName("messages/" + oldest.ToString(CultureInfo.InvariantCulture)),
						}),
				},
			},
		},
		["orderBy"] = new[] { FirestoreValue.Ascending("__name__") },
		["limit"] = MessageService.IdsPerRequest * 2,
	};
}
