using System.Globalization;
using TheBleedingDeacons.Intergroup.Link.Models;

namespace TheBleedingDeacons.Intergroup.Link.Services.Interfaces;

/// <summary>
/// Everything Link asks of its back end.
///
/// <para>What it is for is the test seam: every view model takes this, so none of them
/// needs a network.</para>
/// </summary>
public interface IFellowshipClient
{
	/// <summary>
	/// Begin a sign-in. Answers the nonce for Apple's sheet, and the state that ties the
	/// rest of the flow to this attempt, or null for a provider that needs neither.
	/// </summary>
	Task<SignInStart?> StartSignInAsync(string provider, CancellationToken cancellationToken = default);

	/// <summary>
	/// Finish enrolment: send the public key and the credential, receive
	/// the device token.
	/// </summary>
	Task<EnrolmentResult> EnrolAsync(EnrolmentRequest request, CancellationToken cancellationToken = default);

	/// <summary>
	/// Ask for a link to set or reset a password.
	///
	/// <para>Answers true for any address the server accepted the request
	/// for, which is every syntactically valid one. It deliberately does
	/// not say whether a link was actually sent — that would reveal which
	/// addresses belong to members, which is the thing the endpoint is
	/// careful about. The app must not try to be more helpful than the
	/// server is being.</para>
	/// </summary>
	Task<bool> RequestPasswordLinkAsync(string email, CancellationToken cancellationToken = default);

	/// <summary>
	/// Set a password, using the code from that email.
	/// </summary>
	Task<PasswordSetResult> SetPasswordAsync(string code, string password, CancellationToken cancellationToken = default);

	/// <summary>
	/// One page of messages above <paramref name="sinceId"/>, oldest first,
	/// still sealed. Opening them is the caller's job — see
	/// <see cref="MessagePayloadCipher"/> — because only the caller has
	/// the private key.
	/// </summary>
	Task<InboxPage> FetchInboxAsync(string token, long sinceId, CancellationToken cancellationToken = default);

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
	/// How far each of these sent messages has got, or null when the
	/// server could not be asked.
	///
	/// <para>Only messages this member sent come back. An id they did not
	/// send is simply absent, as is every id on a Fellowship too old to
	/// know about receipts.</para>
	/// </summary>
	Task<IReadOnlyList<MessageReceipt>?> FetchReceiptsAsync(string token, IReadOnlyCollection<long> messageIds, CancellationToken cancellationToken = default);

	/// <summary>
	/// The newest changes to this member's devices, newest first, or null when
	/// they could not be asked for. See <see cref="DeviceChange"/>.
	/// </summary>
	Task<IReadOnlyList<DeviceChange>?> FetchDeviceChangesAsync(string token, CancellationToken cancellationToken = default);

	/// <summary>
	/// The members who joined Link most recently and are to be welcomed, newest first,
	/// or null when they could not be asked for. See <see cref="NewFellow"/>.
	/// </summary>
	Task<IReadOnlyList<NewFellow>?> FetchNewFellowsAsync(string token, CancellationToken cancellationToken = default);

	/// <summary>
	/// Send a message. Recipients are member ids or a committee slug,
	/// never addresses — see <see cref="DirectoryMember"/>.
	/// </summary>
	Task<SendResult> SendAsync(string token, SendRequest request, CancellationToken cancellationToken = default);

	Task<FellowshipDirectory> FetchDirectoryAsync(string token, CancellationToken cancellationToken = default);

	/// <summary>Tell the server this handset's current FCM registration token.</summary>
	Task<bool> UpdatePushTokenAsync(string token, string pushToken, CancellationToken cancellationToken = default);

	/// <summary>
	/// Present a new public key after the platform invalidated the old
	/// keypair.
	///
	/// <para><b>Messages sealed to the old key don't come back.</b> The server can't read
	/// them, so nothing can seal them again. Only messages sent from now on reach the new
	/// key.</para>
	/// </summary>
	Task<RotateKeyResult> RotateKeyAsync(string token, RotateKeyRequest request, CancellationToken cancellationToken = default);

	/// <summary>
	/// Report that this handset cannot open its messages.
	///
	/// <para>Has to be reported rather than inferred: from the server a
	/// handset with a lost private key looks perfectly healthy right up
	/// until a message it cannot read.</para>
	/// </summary>
	Task<bool> ReportKeyFaultAsync(string token, CancellationToken cancellationToken = default);

	/// <summary>Sign out, which revokes this device server-side.</summary>
	Task<bool> SignOutAsync(string token, CancellationToken cancellationToken = default);

	/// <summary>
	/// A short-lived token proving this device to the intergroup's own plugins, or empty
	/// when one can't be had. Never the long-lived token this phone keeps.
	/// </summary>
	Task<string> SessionProofAsync(string token, CancellationToken cancellationToken = default);
}

/// <summary>What starting an Apple sign-in answers.</summary>
public sealed record SignInStart
{
	public required string State { get; init; }

	public string Nonce { get; init; } = string.Empty;
}

/// <summary>What enrolling this handset needs: a credential, and its new public key.</summary>
public sealed record EnrolmentRequest
{
	/// <summary>The state issued at start (Apple).</summary>
	public string State { get; init; } = string.Empty;

	/// <summary>The platform-issued ID token (Apple).</summary>
	public string IdToken { get; init; } = string.Empty;

	/// <summary>A Firebase ID token from native Google sign-in. Sent alone.</summary>
	public string FirebaseToken { get; init; } = string.Empty;

	/// <summary>The address, for the password flow.</summary>
	public string Email { get; init; } = string.Empty;

	/// <summary>
	/// The password, for the password flow.
	///
	/// <para>The one credential this app ever holds in memory that is not
	/// a token. It is sent once and never stored: there is no
	/// "remember me", because a password kept on a handset to save typing
	/// is a password waiting to be read off it.</para>
	/// </summary>
	public string Password { get; init; } = string.Empty;

	/// <summary>Base64 SubjectPublicKeyInfo for this handset's new keypair.</summary>
	public required string PublicKey { get; init; }

	/// <summary>Something a member will recognise in the Devices list.</summary>
	public string Label { get; init; } = string.Empty;

	/// <summary>
	/// The device to take over instead of enrolling, from a backup. Empty for an
	/// ordinary sign-in. <see cref="PublicKey"/> is still needed, because a device
	/// that can't be taken over enrols as new with the same sign-in.
	/// </summary>
	public string TakeOverDeviceId { get; init; } = string.Empty;

	/// <summary>The public half of the backup's key, which the device has to hold now.</summary>
	public string TakeOverPublicKey { get; init; } = string.Empty;

	/// <summary>
	/// The backup's private key, as PKCS#8 PEM. It never leaves the phone: it signs
	/// a statement naming this sign-in, which shows the server that the phone holds
	/// the key and not only the public half every sender is given. Empty sends no
	/// signature, which Fellowship still accepts for now.
	/// </summary>
	public string TakeOverPrivateKey { get; init; } = string.Empty;

	public required string Platform { get; init; }

	public string PushToken { get; init; } = string.Empty;

	/// <summary>
	/// A record prints its members by default, and this one carries a password and
	/// a private key, so it prints neither.
	/// </summary>
	public override string ToString() =>
		$"EnrolmentRequest {{ Platform = {Platform}, Label = {Label}, TakeOverDeviceId = {TakeOverDeviceId} }}";
}

/// <summary>
/// The outcome of an enrolment attempt.
///
/// <para>A failure carries the server's own message where there is one.
/// "That address does not match a member record" is the single most
/// common thing to go wrong here and the only one the member can act on,
/// so it must reach the screen rather than being flattened into
/// "sign-in failed".</para>
/// </summary>
public sealed record EnrolmentResult
{
	public DeviceSession? Session { get; init; }

	public string Error { get; init; } = string.Empty;

	public bool Succeeded => Session is not null;

	/// <summary>
	/// This phone took a backup's device over, so the key it holds now has to be
	/// the backup's rather than the one it offered.
	/// </summary>
	public bool TookOver { get; init; }

	public static EnrolmentResult Failed(string error) => new() { Error = error };

	/// <summary>
	/// Something on this phone threw before the sign-in could finish.
	///
	/// <para>Said on screen, with the exception's own words. Nothing about
	/// it reached the intergroup, so the site's log cannot say what went
	/// wrong, and a handset that has never signed in cannot ship its own
	/// log either: the screen is the only place left to read it.</para>
	/// </summary>
	public static EnrolmentResult Threw(Exception exception)
	{
		ArgumentNullException.ThrowIfNull(exception);

		return Failed($"The sign-in could not finish on this phone.\n{exception.Message}");
	}

	/// <summary>
	/// The sign-in stopped before it reached the intergroup — the member
	/// closed the picker, or the platform said they had.
	///
	/// <para>Not a failure, so no <see cref="Error"/>. It used to say
	/// nothing at all, on the reasoning that the member knew what they
	/// did. That holds for a member who closed the picker, and fails
	/// for one whose phone answered "cancelled" without ever showing
	/// them anything — which Android's account picker does after too many
	/// dismissed prompts. From the screen the two looked identical, and
	/// neither reached the site's log. See <see cref="Notice"/>.</para>
	/// </summary>
	/// <param name="detail">What the platform said, where it said anything.</param>
	public static EnrolmentResult Cancelled(string detail = "") => new() { Detail = detail };

	/// <summary>
	/// What the platform said when a sign-in stopped. Empty when it said
	/// nothing, and for every other outcome.
	/// </summary>
	public string Detail { get; init; } = string.Empty;

	/// <summary>
	/// What the sign-in screen says, neutrally, about a sign-in that
	/// stopped: empty for every other outcome.
	/// </summary>
	public string Notice =>
		Succeeded || Error.Length > 0
			? string.Empty
			: string.IsNullOrWhiteSpace(Detail)
				? "The sign-in stopped before it finished. Please try again."
				: $"The sign-in stopped before it finished.\n{Detail.Trim()}";

	public static EnrolmentResult Ok(DeviceSession session) => new() { Session = session };
}

/// <summary>
/// What replacing this handset's key needs: a fresh proof of who is holding it, as at
/// enrolment, and the public half.
/// </summary>
public sealed record RotateKeyRequest
{
	/// <summary>Base64 SubjectPublicKeyInfo for the new keypair.</summary>
	public required string PublicKey { get; init; }

	/// <summary>The state issued at start (Apple).</summary>
	public string State { get; init; } = string.Empty;

	/// <summary>The platform-issued ID token (Apple).</summary>
	public string IdToken { get; init; } = string.Empty;

	/// <summary>A Firebase ID token from native Google sign-in.</summary>
	public string FirebaseToken { get; init; } = string.Empty;

	/// <summary>The address, for the password flow.</summary>
	public string Email { get; init; } = string.Empty;

	/// <summary>
	/// The password, for the password flow. Sent once and never stored,
	/// as at enrolment.
	/// </summary>
	public string Password { get; init; } = string.Empty;
}

/// <summary>
/// The outcome of presenting a new key.
///
/// <para>Carries the server's own words where there are any, for the
/// same reason enrolment does: "sign in as the member this phone belongs
/// to" is something the person reading it can act on, and flattening it
/// into "that did not work" is not.</para>
/// </summary>
public sealed record RotateKeyResult
{
	public bool Succeeded { get; init; }

	public string Error { get; init; } = string.Empty;

	public static RotateKeyResult Ok() => new() { Succeeded = true };

	public static RotateKeyResult Failed(string error) => new() { Error = error };
}

/// <summary>What setting a password answered.</summary>
public sealed record PasswordSetResult
{
	public bool Succeeded { get; init; }

	/// <summary>
	/// Why not, in words a member can act on.
	///
	/// <para>The server distinguishes a spent or expired code from a
	/// password its policy refuses, and says so — "that link has
	/// expired" and "please use at least 14 characters" call for
	/// completely different responses from whoever is reading them.</para>
	/// </summary>
	public string Error { get; init; } = string.Empty;

	public static PasswordSetResult Ok() => new() { Succeeded = true };

	public static PasswordSetResult Failed(string error) => new() { Error = error };
}

/// <summary>One sealed envelope, exactly as the server sends it.</summary>
public sealed record SealedMessage
{
	public required long Id { get; init; }

	/// <summary>The <c>k</c> field: the content key, wrapped to this device.</summary>
	public required string WrappedKey { get; init; }

	/// <summary>
	/// The <c>p</c> field: nonce, tag, ciphertext, base64.
	///
	/// <para>The id beside these is not part of the envelope — it is what
	/// lets a handset page its poll without opening anything.</para>
	/// </summary>
	public required string Payload { get; init; }

	/// <summary>
	/// Who the server says sent it, or null when it didn't say.
	///
	/// <para>On Firebase the sender's phone writes the sealed payload, so what is
	/// inside is only their word. The server sets this from the sender's sign-in,
	/// and a message that disagrees with it does not open.</para>
	/// </summary>
	public long? SenderMemberId { get; init; }

	/// <summary>
	/// The envelope a push carried.
	///
	/// <para>A push from Fellowship has no <c>s</c>, and its id is left unread
	/// because that one has always come from inside the payload. One from Firebase
	/// has both, and they are checked against what is sealed.</para>
	/// </summary>
	/// <param name="wrappedKey">The <c>k</c> field.</param>
	/// <param name="payload">The <c>p</c> field.</param>
	/// <param name="id">The <c>id</c> field, if the push had one.</param>
	/// <param name="sender">The <c>s</c> field, if the push had one.</param>
	public static SealedMessage FromPush(string wrappedKey, string payload, string? id, string? sender)
	{
		if (string.IsNullOrEmpty(sender))
		{
			return new SealedMessage { Id = 1, WrappedKey = wrappedKey, Payload = payload };
		}

		return new SealedMessage
		{
			Id = long.TryParse(id, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedId) ? parsedId : 0,
			WrappedKey = wrappedKey,
			Payload = payload,
			SenderMemberId = long.TryParse(sender, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedSender) ? parsedSender : -1,
		};
	}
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
	/// names already; <see cref="IFellowshipClient.SendAsync"/> builds its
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
