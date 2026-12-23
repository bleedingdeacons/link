using TheBleedingDeacons.Intergroup.Link.Models;
using TheBleedingDeacons.Intergroup.Link.Services.Interfaces;
using TheBleedingDeacons.Principle.Keys;

namespace TheBleedingDeacons.Intergroup.Link.Services;

/// <summary>
/// Link's back end on Firebase.
///
/// <para>REST over <see cref="HttpClient"/> rather than the native SDKs, so that Link.Core
/// stays plain .NET and all of this can be tested without a phone. Every method answers a
/// value and never throws over a lost network.</para>
///
/// <para><b>The <c>token</c> every method takes is a Firebase refresh token.</b> It lasts
/// until revoked, so it goes only to Google. Anything else gets a short-lived ID token.</para>
///
/// <para><b>The member list stays in WordPress.</b> So the directory, the password check and
/// setting a password all go to the site. The Functions can't ask WordPress anything, because
/// its host turns away Google's servers, so the phone asks the site to vouch for a member or an
/// audience and carries that signed statement to the Function. Signing in and sending therefore
/// fail if WordPress is down. Receiving doesn't touch WordPress at all.</para>
///
/// <para><b>What the server no longer knows.</b> Messages are sealed on the phone, so unread
/// counts and read state can't come from it: <see cref="InboxPage.Unread"/> is always 0,
/// nothing reads that value in the app today, and a message read on one of a member's phones
/// stays unread on another.</para>
///
/// <para><b>The work is in the parts under <c>Services/Firebase</c>.</b> This makes one of
/// each and passes every call to it, so that they share one sign-in. A screen or a service
/// takes the interface it uses, and only what puts the app together names this class.</para>
/// </summary>
public sealed class FirebaseFellowshipClient :
	IEnrolmentClient,
	IPasswordClient,
	IInboxClient,
	IOutboxClient,
	IDirectoryClient,
	IDeviceChangesClient,
	INewFellowsClient,
	ISessionProof
{
	private readonly ISiteClient _site;
	private readonly FirebaseEnrolment _enrolment;
	private readonly FirebaseInbox _inbox;
	private readonly FirebaseOutbox _outbox;
	private readonly FirebaseDirectory _directory;
	private readonly FirebaseRecords _records;

	/// <param name="http">Shared with the site's client, for the same reasons.</param>
	/// <param name="firebase">The project.</param>
	/// <param name="fellowship">The site, for the password check.</param>
	/// <param name="site">What stays in WordPress: the directory and setting a password.</param>
	public FirebaseFellowshipClient(
		HttpClient http,
		FirebaseConfiguration firebase,
		FellowshipConfiguration fellowship,
		ISiteClient site)
	{
		ArgumentNullException.ThrowIfNull(http);
		ArgumentNullException.ThrowIfNull(firebase);
		ArgumentNullException.ThrowIfNull(fellowship);
		_site = site ?? throw new ArgumentNullException(nameof(site));

		var requests = new FirebaseRequests(http, firebase);
		_directory = new FirebaseDirectory(requests, site);
		_enrolment = new FirebaseEnrolment(requests, fellowship, site, _directory);
		_inbox = new FirebaseInbox(requests);
		_outbox = new FirebaseOutbox(requests, site, _directory);
		_records = new FirebaseRecords(requests);
	}

	public Task<SignInStart?> StartSignInAsync(string provider, CancellationToken cancellationToken = default) =>
		_enrolment.StartSignInAsync(provider, cancellationToken);

	public Task<EnrolmentResult> EnrolAsync(EnrolmentRequest request, CancellationToken cancellationToken = default) =>
		_enrolment.EnrolAsync(request, cancellationToken);

	public Task<RotateKeyResult> RotateKeyAsync(string token, RotateKeyRequest request, DeviceKeys keys, CancellationToken cancellationToken = default) =>
		_enrolment.RotateKeyAsync(token, request, keys, cancellationToken);

	public Task<bool> UpdatePushTokenAsync(string token, string pushToken, CancellationToken cancellationToken = default) =>
		_enrolment.UpdatePushTokenAsync(token, pushToken, cancellationToken);

	public Task<bool> SignOutAsync(string token, CancellationToken cancellationToken = default) =>
		_enrolment.SignOutAsync(token, cancellationToken);

	public Task<bool> RequestPasswordLinkAsync(string email, CancellationToken cancellationToken = default) =>
		_site.RequestPasswordLinkAsync(email, cancellationToken);

	public Task<PasswordSetResult> SetPasswordAsync(string code, string password, CancellationToken cancellationToken = default) =>
		_site.SetPasswordAsync(code, password, cancellationToken);

	public Task<InboxPage> FetchInboxAsync(string token, long sinceId, CancellationToken cancellationToken = default) =>
		_inbox.FetchInboxAsync(token, sinceId, cancellationToken);

	public Task<InboxMessage> FetchMessageAsync(string token, long messageId, CancellationToken cancellationToken = default) =>
		_inbox.FetchMessageAsync(token, messageId, cancellationToken);

	public Task<bool> MarkReadAsync(string token, long messageId, CancellationToken cancellationToken = default) =>
		_inbox.MarkReadAsync(token, messageId, cancellationToken);

	public Task<bool> MarkReceivedAsync(string token, IReadOnlyCollection<long> messageIds, CancellationToken cancellationToken = default) =>
		_inbox.MarkReceivedAsync(token, messageIds, cancellationToken);

	public Task<bool> ReportKeyFaultAsync(string token, CancellationToken cancellationToken = default) =>
		_inbox.ReportKeyFaultAsync(token, cancellationToken);

	public Task<SendResult> SendAsync(string token, SendRequest request, CancellationToken cancellationToken = default) =>
		_outbox.SendAsync(token, request, cancellationToken);

	public Task<IReadOnlyList<MessageReceipt>?> FetchReceiptsAsync(string token, IReadOnlyCollection<long> messageIds, CancellationToken cancellationToken = default) =>
		_outbox.FetchReceiptsAsync(token, messageIds, cancellationToken);

	public Task<FellowshipDirectory> FetchDirectoryAsync(string token, CancellationToken cancellationToken = default) =>
		_directory.FetchDirectoryAsync(token, cancellationToken);

	public Task<IReadOnlyList<DeviceChange>?> FetchDeviceChangesAsync(string token, CancellationToken cancellationToken = default) =>
		_records.FetchDeviceChangesAsync(token, cancellationToken);

	public Task<IReadOnlyList<NewFellow>?> FetchNewFellowsAsync(string token, CancellationToken cancellationToken = default) =>
		_records.FetchNewFellowsAsync(token, cancellationToken);

	public Task<string> SessionProofAsync(string token, CancellationToken cancellationToken = default) =>
		_enrolment.SessionProofAsync(token, cancellationToken);
}
