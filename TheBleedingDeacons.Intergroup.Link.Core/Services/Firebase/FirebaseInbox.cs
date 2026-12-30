using System.Globalization;
using System.Net;
using System.Text.Json;
using TheBleedingDeacons.Intergroup.Link.Models;
using TheBleedingDeacons.Intergroup.Link.Services.Interfaces;
using TheBleedingDeacons.Principle;

namespace TheBleedingDeacons.Intergroup.Link.Services;

/// <summary>
/// This phone's inbox: collecting what is in it, and saying what became of it here.
/// </summary>
internal sealed class FirebaseInbox(FirebaseRequests requests) : IInboxClient
{
	/// <summary>Fellowship's own largest poll page.</summary>
	public const int InboxPageSize = 200;

	/// <summary>
	/// How far behind its mark a phone looks for messages.
	///
	/// <para>A message's id is issued when its audience is resolved, and a send
	/// may present one up to ten minutes old. So a message can land with an id
	/// below one already fetched, and looking only above the mark would never
	/// find it. This covers those ten minutes and clock differences between
	/// Google's servers. <see cref="MessageService"/> skips what it already
	/// holds without opening it.</para>
	/// </summary>
	public const long LateArrivalOverlap = 15 * 60 * 1000 * 1024L;

	/// <summary>How many writes go at once when acknowledging a long list.</summary>
	private const int ReceiptWritesAtOnce = 8;

	private readonly FirebaseRequests _requests = requests;
	private readonly FirebaseIdentity _identity = requests.Identity;
	private readonly FirebaseConfiguration _firebase = requests.Configuration;

	public async Task<InboxPage> FetchInboxAsync(string token, long sinceId, CancellationToken cancellationToken = default)
	{
		var (user, failure) = await _identity.CurrentAsync(token, cancellationToken).ConfigureAwait(false);
		if (user is null)
		{
			return InboxPage.Refused(failure);
		}

		var messages = new List<SealedMessage>();
		var from = Math.Max(0, sinceId - LateArrivalOverlap);

		// Keeps going until it is past the mark. Otherwise a full page inside the
		// overlap would look like no progress, and the sync would stop there.
		while (true)
		{
			var (rows, refused) = await _requests.QueryAsync(
				$"{_firebase.Documents}/devices/{Uri.EscapeDataString(user.DeviceId)}:runQuery",
				user,
				InboxQuery(from),
				cancellationToken).ConfigureAwait(false);

			if (rows is null)
			{
				return InboxPage.Refused(refused);
			}

			var last = from;

			foreach (var fields in rows)
			{
				last = Math.Max(last, FirestoreValue.Integer(fields, "seq"));

				if (InboxEntry(fields) is { } message)
				{
					messages.Add(message);
				}
			}

			if (rows.Count < InboxPageSize || last > sinceId || last <= from)
			{
				return new InboxPage { Messages = messages, More = rows.Count == InboxPageSize && last > from };
			}

			from = last;
		}
	}

	public async Task<InboxMessage> FetchMessageAsync(string token, long messageId, CancellationToken cancellationToken = default)
	{
		var (user, _) = await _identity.CurrentAsync(token, cancellationToken).ConfigureAwait(false);
		if (user is null)
		{
			return new InboxMessage();
		}

		var id = messageId.ToString(CultureInfo.InvariantCulture);
		var (json, status) = await _requests.SendAsync(
			HttpMethod.Get,
			new Uri($"{_firebase.Documents}/devices/{Uri.EscapeDataString(user.DeviceId)}/inbox/{id}"),
			user.IdToken,
			body: null,
			cancellationToken).ConfigureAwait(false);

		return new InboxMessage
		{
			Message = status is { } arrived && FirebaseRequests.IsSuccess(arrived) && json is { } document ? InboxEntry(document) : null,
			Gone = status == HttpStatusCode.NotFound,
		};
	}

	/// <summary>A message out of an inbox document, or null when it doesn't hold one.</summary>
	private static SealedMessage? InboxEntry(JsonElement document)
	{
		var seq = FirestoreValue.Integer(document, "seq");
		var ciphertext = FirestoreValue.Text(document, "c");
		var payload = FirestoreValue.Text(document, "p");

		return seq <= 0 || ciphertext.Length == 0 || payload.Length == 0
			? null
			: new SealedMessage
			{
				Id = seq,
				Envelope = new Envelope((int)FirestoreValue.Integer(document, "v"), ciphertext, payload),
				SenderMemberId = FirestoreValue.Integer(document, "senderMemberId"),
			};
	}

	public async Task<bool> MarkReadAsync(string token, long messageId, CancellationToken cancellationToken = default)
	{
		var (user, _) = await _identity.CurrentAsync(token, cancellationToken).ConfigureAwait(false);
		if (user is null)
		{
			return false;
		}

		var status = await WriteReceiptAsync(user, messageId, "readAt", cancellationToken).ConfigureAwait(false);

		return status is { } arrived && FirebaseRequests.IsSuccess(arrived);
	}

	public async Task<bool> MarkReceivedAsync(
		string token,
		IReadOnlyCollection<long> messageIds,
		CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(messageIds);

		if (messageIds.Count == 0)
		{
			return true;
		}

		var (user, _) = await _identity.CurrentAsync(token, cancellationToken).ConfigureAwait(false);
		if (user is null)
		{
			return false;
		}

		// One write each rather than a batch. A rule on a receipt reads the
		// message, a batched write has a low limit on those reads, and one
		// refused receipt would fail all the others with it.
		//
		// A refusal counts as accepted, as Fellowship ignores an id never addressed
		// to this member. Otherwise a message since swept from the server would be
		// asked about on every sync, for ever.
		var arrived = true;

		try
		{
			await Parallel.ForEachAsync(
				messageIds,
				new ParallelOptions { MaxDegreeOfParallelism = ReceiptWritesAtOnce, CancellationToken = cancellationToken },
				async (id, cancelled) =>
				{
					var status = await WriteReceiptAsync(user, id, "receivedAt", cancelled).ConfigureAwait(false);
					if (status is null || status >= HttpStatusCode.InternalServerError)
					{
						Volatile.Write(ref arrived, false);
					}
				}).ConfigureAwait(false);
		}
		catch (OperationCanceledException)
		{
			return false;
		}

		return Volatile.Read(ref arrived);
	}

	public async Task<bool> ReportKeyFaultAsync(string token, CancellationToken cancellationToken = default)
	{
		var fields = new Dictionary<string, object>(StringComparer.Ordinal)
		{
			["keyFault"] = new Dictionary<string, object>(StringComparer.Ordinal) { ["booleanValue"] = true },
		};

		return await _requests.UpdateDeviceAsync(token, "keyFault", fields, cancellationToken).ConfigureAwait(false);
	}

	private async Task<HttpStatusCode?> WriteReceiptAsync(
		FirebaseUser user,
		long messageId,
		string field,
		CancellationToken cancellationToken)
	{
		var id = messageId.ToString(CultureInfo.InvariantCulture);
		var member = user.MemberId.ToString(CultureInfo.InvariantCulture);
		var uri = new Uri($"{_firebase.Documents}/messages/{id}/receipts/{member}?updateMask.fieldPaths={field}");

		var body = new Dictionary<string, object>(StringComparer.Ordinal)
		{
			["fields"] = new Dictionary<string, object>(StringComparer.Ordinal)
			{
				[field] = new Dictionary<string, object>(StringComparer.Ordinal)
				{
					["timestampValue"] = DateTimeOffset.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
				},
			},
		};

		var (_, status) = await _requests.SendAsync(HttpMethod.Patch, uri, user.IdToken, body, cancellationToken).ConfigureAwait(false);

		return status;
	}

	private static Dictionary<string, object> InboxQuery(long from) => new(StringComparer.Ordinal)
	{
		["from"] = new[] { new Dictionary<string, object>(StringComparer.Ordinal) { ["collectionId"] = "inbox" } },
		["where"] = FirestoreValue.Filter("seq", "GREATER_THAN", FirestoreValue.Integer(from)),
		["orderBy"] = new[] { FirestoreValue.Ascending("seq") },
		["limit"] = InboxPageSize,
	};
}
