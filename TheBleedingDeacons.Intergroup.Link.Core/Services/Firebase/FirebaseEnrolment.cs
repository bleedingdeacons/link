using System.Buffers.Text;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using Serilog;
using TheBleedingDeacons.Intergroup.Link.Models;
using TheBleedingDeacons.Intergroup.Link.Services.Interfaces;
using TheBleedingDeacons.Principle.Keys;

namespace TheBleedingDeacons.Intergroup.Link.Services;

/// <summary>
/// Signing in, enrolling or taking over a device, replacing its keys, and signing out.
/// </summary>
internal sealed class FirebaseEnrolment(
	FirebaseRequests requests,
	FellowshipConfiguration fellowship,
	ISiteClient site,
	FirebaseDirectory directory) : IEnrolmentClient, ISessionProof
{
	private const string CouldNotSignIn = "The sign-in did not complete. Please try again.";

	/// <summary>
	/// The refusals that say this backup's device can't be taken over, and leave the
	/// sign-in unspent so the phone can enrol as new with it. Anything else, such as
	/// not being a member or no network, stops the sign-in where it is.
	/// </summary>
	private static readonly HashSet<string> NotThisPhonesToTake = new(StringComparer.Ordinal)
	{
		"fellowship_key_mismatch",
		"fellowship_no_such_device",
		"fellowship_device_revoked",
	};

	private readonly FirebaseRequests _requests = requests;
	private readonly FirebaseIdentity _identity = requests.Identity;
	private readonly FirebaseConfiguration _firebase = requests.Configuration;
	private readonly FellowshipConfiguration _fellowship = fellowship;
	private readonly ISiteClient _site = site;
	private readonly FirebaseDirectory _directory = directory;

	/// <summary>
	/// Begin a sign-in. Only Apple needs one here.
	///
	/// <para>Nothing is asked of the server: the nonce only has to tie Apple's
	/// answer to this attempt, and Firebase checks it. Apple is given the hash
	/// and Firebase the raw value, which is the way round Firebase requires.
	/// Google needs nothing started, so it answers null.</para>
	/// </summary>
	public Task<SignInStart?> StartSignInAsync(string provider, CancellationToken cancellationToken = default)
	{
		if (provider != "apple")
		{
			return Task.FromResult<SignInStart?>(null);
		}

		var raw = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));

		return Task.FromResult<SignInStart?>(new SignInStart
		{
			State = raw,
			Nonce = Convert.ToHexStringLower(SHA256.HashData(FirebaseHttp.Utf8(raw))),
		});
	}

	public async Task<EnrolmentResult> EnrolAsync(EnrolmentRequest request, CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(request);

		if (!_firebase.IsConfigured)
		{
			// A packaging mistake rather than anything the member did, so it says so.
			return EnrolmentResult.Failed("This build of Link has no Firebase configuration, so it can't sign in.");
		}

		var (identity, refusal) = await ProveAsync(
			request.FirebaseToken, request.IdToken, request.State, request.Email, request.Password, cancellationToken).ConfigureAwait(false);
		if (identity is null)
		{
			return EnrolmentResult.Failed(refusal);
		}

		// Asked once and carried to both calls below: a takeover refused for its own
		// reasons enrols as new with the same sign-in and the same statement.
		var attestation = await _site.AttestMemberAsync(identity, cancellationToken).ConfigureAwait(false);
		if (!attestation.Succeeded)
		{
			return EnrolmentResult.Failed(attestation.Error);
		}

		var data = new Dictionary<string, object>(StringComparer.Ordinal)
		{
			["platform"] = request.Platform,
			["attestation"] = attestation.Token,
		};

		AddIfPresent(data, "label", request.Label);
		AddIfPresent(data, "pushToken", request.PushToken);

		if (TakeoverSignature(request, identity) is { } signature)
		{
			var taking = new Dictionary<string, object>(data, StringComparer.Ordinal)
			{
				["deviceId"] = request.TakeOverDeviceId,
				["keySignature"] = signature,
			};

			var taken = await _requests.CallAsync("takeOverDevice", identity, taking, cancellationToken).ConfigureAwait(false);
			if (taken.Succeeded)
			{
				var moved = await SignedInAsDeviceAsync(taken.Result, cancellationToken).ConfigureAwait(false);

				return moved.Succeeded ? moved with { TookOver = true } : moved;
			}

			if (!NotThisPhonesToTake.Contains(taken.Reason))
			{
				return EnrolmentResult.Failed(taken.Words("This phone could not take over. Please try again."));
			}

			Log.Information("The backup's device can't be taken over ({Reason}), so this phone is enrolling as new", taken.Reason);
		}

		AddPublicKeys(data, request.Keys);

		var enrolled = await _requests.CallAsync("enrol", identity, data, cancellationToken).ConfigureAwait(false);
		if (!enrolled.Succeeded)
		{
			return EnrolmentResult.Failed(enrolled.Words("This device could not be enrolled. Please try again."));
		}

		return await SignedInAsDeviceAsync(enrolled.Result, cancellationToken).ConfigureAwait(false);
	}

	/// <summary>Become the device a Function has just answered with.</summary>
	private async Task<EnrolmentResult> SignedInAsDeviceAsync(JsonElement answer, CancellationToken cancellationToken)
	{
		var customToken = FirebaseHttp.Text(answer, "token");
		var deviceId = FirebaseHttp.Text(answer, "deviceId");
		var signedIn = customToken.Length == 0
			? null
			: await _identity.SignInWithCustomTokenAsync(customToken, cancellationToken).ConfigureAwait(false);

		if (signedIn?.User is null)
		{
			return EnrolmentResult.Failed("This device could not be enrolled. Please try again.");
		}

		await _identity.HoldAsync(signedIn, cancellationToken).ConfigureAwait(false);

		// The member's name is learnt from the directory after the sign-in, not during it:
		// asking WordPress here held every sign-in up by a second for a name nothing needs
		// yet. See MessageService.LearnNamesAsync. Forgotten here, because a name kept from
		// an earlier sign-in could be somebody else's.
		_directory.ForgetOwnName();

		return EnrolmentResult.Ok(new DeviceSession
		{
			Token = signedIn.RefreshToken,
			FirebaseDeviceId = deviceId,
			MemberId = FirebaseHttp.Number(answer, "memberId"),
		});
	}

	public async Task<bool> UpdatePushTokenAsync(string token, string pushToken, CancellationToken cancellationToken = default)
	{
		var fields = new Dictionary<string, object>(StringComparer.Ordinal)
		{
			["pushToken"] = new Dictionary<string, object>(StringComparer.Ordinal) { ["stringValue"] = pushToken ?? string.Empty },
		};

		return await _requests.UpdateDeviceAsync(token, "pushToken", fields, cancellationToken).ConfigureAwait(false);
	}

	public async Task<RotateKeyResult> RotateKeyAsync(
		string token,
		RotateKeyRequest request,
		DeviceKeys keys,
		CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(request);
		ArgumentNullException.ThrowIfNull(keys);

		var (user, _) = await _identity.CurrentAsync(token, cancellationToken).ConfigureAwait(false);
		if (user is null)
		{
			return RotateKeyResult.Failed("This device is not signed in.");
		}

		var (identity, refusal) = await ProveAsync(
			request.FirebaseToken, request.IdToken, request.State, request.Email, request.Password, cancellationToken).ConfigureAwait(false);
		if (identity is null)
		{
			return RotateKeyResult.Failed(refusal);
		}

		var attestation = await _site.AttestMemberAsync(identity, cancellationToken).ConfigureAwait(false);
		if (!attestation.Succeeded)
		{
			return RotateKeyResult.Failed(attestation.Error);
		}

		var data = new Dictionary<string, object>(StringComparer.Ordinal)
		{
			["deviceId"] = user.DeviceId,
			["attestation"] = attestation.Token,
		};

		AddPublicKeys(data, keys);

		var replaced = await _requests.CallAsync("replaceKey", identity, data, cancellationToken).ConfigureAwait(false);

		return replaced.Succeeded
			? RotateKeyResult.Ok()
			: RotateKeyResult.Failed(replaced.Words("That did not work. Please try again."));
	}

	public async Task<bool> SignOutAsync(string token, CancellationToken cancellationToken = default)
	{
		var (user, _) = await _identity.CurrentAsync(token, cancellationToken).ConfigureAwait(false);
		if (user is null)
		{
			return false;
		}

		var signedOut = await _requests.CallAsync(
			"signOut",
			user.IdToken,
			new Dictionary<string, object>(StringComparer.Ordinal),
			cancellationToken).ConfigureAwait(false);

		await _identity.ForgetAsync().ConfigureAwait(false);
		_directory.ForgetOwnName();

		return signedOut.Succeeded;
	}

	public async Task<string> SessionProofAsync(string token, CancellationToken cancellationToken = default)
	{
		var (user, _) = await _identity.CurrentAsync(token, cancellationToken).ConfigureAwait(false);

		return user?.IdToken ?? string.Empty;
	}

	/// <summary>
	/// An identity token from whichever credential was gathered, or the words to
	/// show instead.
	///
	/// <para>The password goes to Fellowship, because it stays in Unity, and only
	/// ever there.</para>
	/// </summary>
	private async Task<(string? IdToken, string Refusal)> ProveAsync(
		string firebaseToken,
		string appleToken,
		string rawNonce,
		string email,
		string password,
		CancellationToken cancellationToken)
	{
		if (firebaseToken.Length > 0)
		{
			return (firebaseToken, string.Empty);
		}

		if (password.Length > 0)
		{
			var (customToken, refusal) = await PasswordTokenAsync(email, password, cancellationToken).ConfigureAwait(false);
			if (customToken is null)
			{
				return (null, refusal);
			}

			var signedIn = await _identity.SignInWithCustomTokenAsync(customToken, cancellationToken).ConfigureAwait(false);

			return signedIn is null ? (null, CouldNotSignIn) : (signedIn.IdToken, string.Empty);
		}

		if (appleToken.Length > 0 && rawNonce.Length > 0)
		{
			var signedIn = await _identity.SignInWithAppleAsync(appleToken, rawNonce, cancellationToken).ConfigureAwait(false);

			return signedIn is null ? (null, CouldNotSignIn) : (signedIn.IdToken, string.Empty);
		}

		return (null, "Please sign in with Google, Apple or your password.");
	}

	/// <summary>
	/// The backup's key signing <c>takeoverStatement()</c> from Fellowship's Functions, or
	/// null when there is no device to take over or no signature to be had, and the phone
	/// enrols as new.
	///
	/// <para>The statement names this sign-in, by the uid and <c>auth_time</c> of the
	/// identity token the call carries, so a signature can't be kept and used for another
	/// one. Neither the keys nor the token is logged.</para>
	/// </summary>
	private static string? TakeoverSignature(EnrolmentRequest request, string identityToken)
	{
		if (request.TakeOverDeviceId.Length == 0 || request.TakeOverKeys is not { CanSign: true } keys)
		{
			return null;
		}

		var statement = TakeoverStatement(request.TakeOverDeviceId, identityToken);
		if (statement.Length == 0)
		{
			Log.Warning("The sign-in's token could not be read, so the backup's device can't be taken over and this phone is enrolling as new");

			return null;
		}

		return keys.Sign(statement);
	}

	/// <summary>
	/// <c>takeover:&lt;deviceId&gt;:&lt;uid&gt;:&lt;auth_time&gt;</c>, read from the identity
	/// token's own claims, or empty. Not verified here: Firebase verifies it when it
	/// arrives, and a token that has been tampered with only spoils its own signature.
	/// </summary>
	private static string TakeoverStatement(string deviceId, string identityToken)
	{
		var parts = identityToken.Split('.');
		if (parts.Length != 3)
		{
			return string.Empty;
		}

		try
		{
			using var claims = JsonDocument.Parse(Base64Url.DecodeFromChars(parts[1]));
			var root = claims.RootElement;

			var uid = FirebaseHttp.Text(root, "sub");
			if (uid.Length == 0)
			{
				uid = FirebaseHttp.Text(root, "user_id");
			}

			var authTime = FirebaseHttp.Number(root, "auth_time");

			return uid.Length == 0 || authTime <= 0
				? string.Empty
				: string.Create(CultureInfo.InvariantCulture, $"takeover:{deviceId}:{uid}:{authTime}");
		}
		catch (Exception e) when (e is JsonException or FormatException)
		{
			return string.Empty;
		}
	}

	private async Task<(string? Token, string Refusal)> PasswordTokenAsync(
		string email,
		string password,
		CancellationToken cancellationToken)
	{
		var body = new Dictionary<string, string>(StringComparer.Ordinal)
		{
			["email"] = email,
			["password"] = password,
		};

		var (json, status) = await _requests.SendAsync(
			HttpMethod.Post,
			_fellowship.Route("auth/identity/password"),
			bearer: null,
			body,
			cancellationToken).ConfigureAwait(false);

		if (status is null)
		{
			return (null, "Could not reach the intergroup. Check your connection and try again.");
		}

		var token = json is null ? string.Empty : FirebaseHttp.Text(json.Value, "token");
		if (FirebaseRequests.IsSuccess(status.Value) && token.Length > 0)
		{
			return (token, string.Empty);
		}

		var message = json is null ? string.Empty : FirebaseHttp.Text(json.Value, "message");

		return (null, message.Length > 0 ? message : CouldNotSignIn);
	}

	private static void AddPublicKeys(Dictionary<string, object> into, DeviceKeys keys)
	{
		into["kemPublicKey"] = keys.KemPublicKey;
		into["signingPublicKey"] = keys.SigningPublicKey ?? throw new ArgumentException("This phone's keys can't sign.", nameof(keys));
	}

	private static void AddIfPresent(Dictionary<string, object> into, string key, string value)
	{
		if (value.Length > 0)
		{
			into[key] = value;
		}
	}
}
