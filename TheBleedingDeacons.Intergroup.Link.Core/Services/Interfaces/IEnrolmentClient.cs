using TheBleedingDeacons.Intergroup.Link.Models;
using TheBleedingDeacons.Principle.Keys;

namespace TheBleedingDeacons.Intergroup.Link.Services.Interfaces;

/// <summary>
/// Signing this phone in, keeping what the server holds about it up to date, and signing it out.
/// </summary>
public interface IEnrolmentClient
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
	/// Present new public keys after the platform invalidated the old ones.
	///
	/// <para><b>Messages sealed to the old keys don't come back.</b> The server can't read
	/// them, so nothing can seal them again. Only messages sent from now on reach the new
	/// keys.</para>
	/// </summary>
	Task<RotateKeyResult> RotateKeyAsync(string token, RotateKeyRequest request, DeviceKeys keys, CancellationToken cancellationToken = default);

	/// <summary>Tell the server this handset's current FCM registration token.</summary>
	Task<bool> UpdatePushTokenAsync(string token, string pushToken, CancellationToken cancellationToken = default);

	/// <summary>Sign out, which revokes this device server-side.</summary>
	Task<bool> SignOutAsync(string token, CancellationToken cancellationToken = default);
}

/// <summary>What starting an Apple sign-in answers.</summary>
public sealed record SignInStart
{
	public required string State { get; init; }

	public string Nonce { get; init; } = string.Empty;
}

/// <summary>What enrolling this handset needs: a credential, and its new keys.</summary>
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

	/// <summary>This handset's new keys. Only the public halves are sent.</summary>
	public required DeviceKeys Keys { get; init; }

	/// <summary>Something a member will recognise in the Devices list.</summary>
	public string Label { get; init; } = string.Empty;

	/// <summary>
	/// The device to take over instead of enrolling, from a backup. Empty for an
	/// ordinary sign-in. <see cref="Keys"/> are still needed, because a device
	/// that can't be taken over enrols as new with the same sign-in.
	/// </summary>
	public string TakeOverDeviceId { get; init; } = string.Empty;

	/// <summary>
	/// The backup's keys. They never leave the phone: they sign a statement naming this
	/// sign-in, which shows the server that the phone holds the device's private key.
	/// </summary>
	public DeviceKeys? TakeOverKeys { get; init; }

	public required string Platform { get; init; }

	public string PushToken { get; init; } = string.Empty;

	/// <summary>
	/// A record prints its members by default, and this one carries a password, so it
	/// doesn't.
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
/// enrolment.
/// </summary>
public sealed record RotateKeyRequest
{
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
