using TheBleedingDeacons.Intergroup.Link.Models;

namespace TheBleedingDeacons.Intergroup.Link.Services.Interfaces;

/// <summary>Sending, and asking how far what was sent has got.</summary>
public interface IOutboxClient
{
	/// <summary>
	/// Send a message. Recipients are member ids or a committee slug,
	/// never addresses — see <see cref="DirectoryMember"/>.
	/// </summary>
	Task<SendResult> SendAsync(string token, SendRequest request, CancellationToken cancellationToken = default);

	/// <summary>
	/// How far each of these sent messages has got, or null when the
	/// server could not be asked.
	///
	/// <para>Only messages this member sent come back. An id they did not
	/// send is simply absent, as is every id on a Fellowship too old to
	/// know about receipts.</para>
	/// </summary>
	Task<IReadOnlyList<MessageReceipt>?> FetchReceiptsAsync(string token, IReadOnlyCollection<long> messageIds, CancellationToken cancellationToken = default);
}

/// <summary>What the app posts to send a message.</summary>
public sealed record SendRequest
{
	public required string Subject { get; init; }

	public required string Body { get; init; }

	/// <summary>Opaque Unity member ids from the directory. Never addresses.</summary>
	public IReadOnlyList<long> MemberIds { get; init; } = [];

	/// <summary>
	/// Committee slugs, when the site allows committee sends from the app.
	///
	/// <para>A list, and it may travel alongside <see cref="MemberIds"/>.
	/// Fellowship refused that combination until 2026-09-11 — one audience
	/// per message — and the workaround was to send twice, which is worse
	/// for anybody who is in both.</para>
	/// </summary>
	public IReadOnlyList<string> Committees { get; init; } = [];

	/// <summary>
	/// Every GSR, resolved by Fellowship when it sends — including GSRs the
	/// directory does not list. May travel alongside the other two.
	/// </summary>
	public bool AllGsrs { get; init; }

	/// <summary>The message being replied to, or 0.</summary>
	public long ReplyToId { get; init; }

	/// <summary>
	/// Who it is going to, in the names the sender picked — kept beside
	/// the sent copy on this phone.
	///
	/// <para><b>Never sent.</b> The server addresses by id and has the
	/// names already; <see cref="IOutboxClient.SendAsync"/> builds its
	/// body field by field and this is not one of them.</para>
	/// </summary>
	public string To { get; init; } = string.Empty;

	/// <summary>
	/// This request addressed to the recipients chosen in Compose: members
	/// by id, committees by slug, All GSRs as a flag, and the names for
	/// <see cref="To"/>.
	///
	/// <para>Here rather than in Compose so the one place that decides how
	/// a chip becomes a field on the wire is the one the specs exercise.
	/// Filtering members as "not a committee" was right until there was a
	/// third kind, and would then have sent All GSRs as member id 0.</para>
	/// </summary>
	public SendRequest AddressedTo(IEnumerable<Recipient> chosen)
	{
		ArgumentNullException.ThrowIfNull(chosen);

		var recipients = chosen.ToList();

		return this with
		{
			MemberIds = [.. recipients.Where(r => r.IsMember).Select(r => r.MemberId)],
			Committees = [.. recipients.Where(r => r.IsCommittee).Select(r => r.CommitteeSlug)],
			AllGsrs = recipients.Exists(r => r.IsAllGsrs),
			To = string.Join(", ", recipients.Select(r => r.Name)),
		};
	}
}

/// <summary>The outcome of a send.</summary>
public sealed record SendResult
{
	public long MessageId { get; init; }

	public int Recipients { get; init; }

	/// <summary>
	/// How many members it was addressed to, on Firebase, or 0 from Fellowship.
	///
	/// <para>A member with no device when a message is sent never gets it, because
	/// there is no key to seal it to. So this can be more than
	/// <see cref="Recipients"/>, and the difference is worth telling the
	/// sender.</para>
	/// </summary>
	public int Addressed { get; init; }

	/// <summary>Unix seconds, as the server recorded the send, or 0 if it did not say.</summary>
	public long CreatedAt { get; init; }

	public string Error { get; init; } = string.Empty;

	public bool Succeeded => MessageId > 0;

	/// <summary>
	/// What to tell the sender about members this didn't reach, or empty when it
	/// reached everyone. They had no phone to seal it to, and it won't wait for them.
	/// </summary>
	public string Shortfall
	{
		get
		{
			var missed = Addressed - Recipients;

			return missed <= 0
				? string.Empty
				: $"Sent to {Recipients} of {Addressed} members. {(missed == 1 ? "The other member doesn't" : $"The other {missed} members don't")} have Link yet, so they won't get this message.";
		}
	}

	public static SendResult Failed(string error) => new() { Error = error };
}
