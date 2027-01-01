using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using TheBleedingDeacons.Intergroup.Link.Models;
using TheBleedingDeacons.Intergroup.Link.Services;
using TheBleedingDeacons.Intergroup.Link.Services.Interfaces;
using TheBleedingDeacons.Principle;
using TheBleedingDeacons.Principle.Keys;
using Xunit;

namespace TheBleedingDeacons.Intergroup.Link.Tests;

/// <summary>
/// Link's Firebase client against a stand-in for Google.
///
/// <para>These pin what the phone sends and how it reads the answers. They can't
/// show that Google agrees: the Functions' and rules' own tests cover the other
/// side, and the two meet for real on a phone at step 8.</para>
/// </summary>
public sealed class FirebaseFellowshipClientTests
{
	private const string RefreshToken = "refresh-token";
	private const string DeviceId = "d_abc";
	private const long MemberId = 7;
	private const long MessageId = 1_835_000_000_000L * 1024;
	private const string MemberAttestation = "member-attestation";
	private const string AudienceAttestation = "audience-attestation";

	private static readonly string IdToken = Jwt(DeviceId, MemberId);

	/// <summary>The identity sign-in's token, not the device's: a different uid, and an auth_time.</summary>
	private static readonly string Identity = IdentityJwt("identity-uid", 1_764_400_000);

	/// <summary>The new keys of the phone that is enrolling.</summary>
	private static readonly DeviceKeys NewKeys = Sealing.NewKeys();

	/// <summary>The keys a backup holds.</summary>
	private static readonly DeviceKeys BackupKeys = Sealing.NewKeys();

	private readonly FakeGoogle _google = new();
	private readonly SiteStub _site = new();

	[Fact]
	public async Task EnrollingWithAGoogleTokenEndsWithARefreshTokenInTheSession()
	{
		_google.Enrols();
		_site.Directory = new FellowshipDirectory { Members = [new DirectoryMember { Id = MemberId, Name = "Dave B" }] };

		var result = await Client().EnrolAsync(new EnrolmentRequest
		{
			FirebaseToken = "google-identity",
			Keys = NewKeys,
			Platform = "android",
			Label = "Pixel",
		});

		Assert.True(result.Succeeded);
		Assert.Equal(RefreshToken, result.Session!.Token);
		Assert.Equal(DeviceId, result.Session.FirebaseDeviceId);
		Assert.Equal(MemberId, result.Session.MemberId);

		var enrol = _google.Only("/enrol");
		Assert.Equal("Bearer google-identity", enrol.Authorization);

		var data = JsonDocument.Parse(enrol.Body).RootElement.GetProperty("data");
		AssertPublicKeys(NewKeys, data);
		Assert.Equal("android", data.GetProperty("platform").GetString());
		Assert.Equal("Pixel", data.GetProperty("label").GetString());
		Assert.False(data.TryGetProperty("pushToken", out _));

		// The site vouched for the sign-in, and the Function is shown that.
		Assert.Equal(["google-identity"], _site.MemberAskedWith);
		Assert.Equal(MemberAttestation, data.GetProperty("attestation").GetString());

		// The directory isn't asked during the sign-in: it held every sign-in up, and
		// the name is learnt straight afterwards instead.
		Assert.Empty(_site.DirectoryAskedWith);
		Assert.Empty(result.Session.MemberName);
	}

	[Fact]
	public async Task TakingOverAskedForGivesThisPhoneThatDeviceAndEnrolsNothing()
	{
		_google.TakesOver();

		var result = await Client().EnrolAsync(TakingOver());

		Assert.True(result.TookOver);
		Assert.Equal(DeviceId, result.Session!.FirebaseDeviceId);
		Assert.Equal(MemberId, result.Session.MemberId);
		Assert.Equal(RefreshToken, result.Session.Token);
		Assert.DoesNotContain(_google.Requests, r => r.Url.Contains("/enrol", StringComparison.Ordinal));

		var taking = _google.Only("/takeOverDevice");
		Assert.Equal("Bearer " + Identity, taking.Authorization);

		var data = JsonDocument.Parse(taking.Body).RootElement.GetProperty("data");
		Assert.Equal(DeviceId, data.GetProperty("deviceId").GetString());
		Assert.False(data.TryGetProperty("kemPublicKey", out _));
		Assert.False(data.TryGetProperty("signingPublicKey", out _));
		Assert.Equal("ios", data.GetProperty("platform").GetString());
		Assert.Equal("New phone", data.GetProperty("label").GetString());
		Assert.Equal("push", data.GetProperty("pushToken").GetString());
		Assert.Equal(MemberAttestation, data.GetProperty("attestation").GetString());
	}

	[Fact]
	public async Task AnOrdinarySignInTakesNothingOver()
	{
		_google.Enrols();

		var result = await Client().EnrolAsync(new EnrolmentRequest { FirebaseToken = "google-identity", Keys = NewKeys, Platform = "android" });

		Assert.False(result.TookOver);
		Assert.DoesNotContain(_google.Requests, r => r.Url.Contains("takeOverDevice", StringComparison.Ordinal));
	}

	[Theory]
	[InlineData("fellowship_key_mismatch")]
	[InlineData("fellowship_no_such_device")]
	[InlineData("fellowship_device_revoked")]
	public async Task ADeviceThatCanNotBeTakenOverEnrolsAsNewWithTheSameSignIn(string reason)
	{
		_google.Enrols();
		_google.Routes["/takeOverDevice"] = _ => Refusal(reason, "No.");

		var result = await Client().EnrolAsync(TakingOver());

		Assert.True(result.Succeeded);
		Assert.False(result.TookOver);

		var enrol = _google.Only("/enrol");
		Assert.Equal("Bearer " + Identity, enrol.Authorization);

		// Its own new keys, not the backup's, and the takeover's proof left behind.
		var data = JsonDocument.Parse(enrol.Body).RootElement.GetProperty("data");
		AssertPublicKeys(NewKeys, data);
		Assert.False(data.TryGetProperty("keySignature", out _));
		Assert.False(data.TryGetProperty("deviceId", out _));

		// The same statement, asked for once, carried to both.
		Assert.Single(_site.MemberAskedWith);
		Assert.Equal(MemberAttestation, data.GetProperty("attestation").GetString());
		Assert.Equal(
			MemberAttestation,
			JsonDocument.Parse(_google.Only("/takeOverDevice").Body).RootElement.GetProperty("data").GetProperty("attestation").GetString());
	}

	[Fact]
	public async Task ASiteThatWillNotVouchStopsTheSignInWithItsOwnWords()
	{
		_google.Enrols();
		_site.MemberAnswer = Attestation.Refused("That address does not match a member record.");

		var result = await Client().EnrolAsync(TakingOver());

		Assert.False(result.Succeeded);
		Assert.Equal("That address does not match a member record.", result.Error);
		Assert.DoesNotContain(_google.Requests, r => r.Url.Contains("/takeOverDevice", StringComparison.Ordinal));
		Assert.DoesNotContain(_google.Requests, r => r.Url.Contains("/enrol", StringComparison.Ordinal));
	}

	[Fact]
	public async Task ASiteThatCanNotBeReachedDuringSignInSaysSo()
	{
		_google.Enrols();
		_site.MemberAnswer = Attestation.NotReached("Could not reach the intergroup. Check your connection and try again.");

		var result = await Client().EnrolAsync(new EnrolmentRequest { FirebaseToken = "google-identity", Keys = NewKeys, Platform = "android" });

		Assert.False(result.Succeeded);
		Assert.Contains("Could not reach the intergroup", result.Error, StringComparison.Ordinal);
		Assert.DoesNotContain(_google.Requests, r => r.Url.Contains("/enrol", StringComparison.Ordinal));
	}

	[Fact]
	public async Task AppleIsAskedOnceWhenATakeoverIsRefused()
	{
		// Firebase refuses an Apple credential presented twice.
		_google.Enrols();
		_google.Routes["/takeOverDevice"] = _ => Refusal("fellowship_key_mismatch", "No.");
		_google.Routes["signInWithIdp"] = _ => FakeGoogle.Json($$"""{"idToken":"{{Identity}}","refreshToken":"r","expiresIn":"3600"}""");

		var result = await Client().EnrolAsync(new EnrolmentRequest
		{
			IdToken = "apple-token",
			State = "state",
			Keys = NewKeys,
			Platform = "ios",
			TakeOverDeviceId = DeviceId,
			TakeOverKeys = BackupKeys,
		});

		Assert.True(result.Succeeded);
		_google.Only("signInWithIdp");
	}

	[Fact]
	public async Task NotBeingAMemberStopsTheSignInRatherThanEnrolling()
	{
		_google.Enrols();
		_google.Routes["/takeOverDevice"] = _ => Refusal("fellowship_not_a_member", "That address does not match a member record.");

		var result = await Client().EnrolAsync(TakingOver());

		Assert.False(result.Succeeded);
		Assert.Equal("That address does not match a member record.", result.Error);
		Assert.DoesNotContain(_google.Requests, r => r.Url.Contains("/enrol", StringComparison.Ordinal));
	}

	[Fact]
	public async Task NoAnswerToATakeoverStopsTheSignInRatherThanEnrolling()
	{
		_google.Enrols();
		_google.Routes["/takeOverDevice"] = _ => throw new HttpRequestException("offline");

		var result = await Client().EnrolAsync(TakingOver());

		Assert.False(result.Succeeded);
		Assert.NotEmpty(result.Error);
		Assert.DoesNotContain(_google.Requests, r => r.Url.Contains("/enrol", StringComparison.Ordinal));
	}

	[Fact]
	public async Task ATakeoverIsSignedWithTheBackupsKeyForExactlyThisSignIn()
	{
		_google.TakesOver();

		var result = await Client().EnrolAsync(TakingOver());

		Assert.True(result.TookOver);

		var signature = KeySignature();

		Assert.True(Verifies(BackupKeys, $"takeover:{DeviceId}:identity-uid:1764400000", signature));

		// Bound to this sign-in: not the device's uid, not another sign-in's time.
		Assert.False(Verifies(BackupKeys, $"takeover:{DeviceId}:{DeviceId}:1764400000", signature));
		Assert.False(Verifies(BackupKeys, $"takeover:{DeviceId}:identity-uid:1764400001", signature));
		Assert.False(Verifies(BackupKeys, $"takeover:d_other:identity-uid:1764400000", signature));
		Assert.False(Verifies(NewKeys, $"takeover:{DeviceId}:identity-uid:1764400000", signature));

		// The private keys are used here and never sent.
		Assert.DoesNotContain(_google.Requests, r => r.Body.Contains("principle-keys", StringComparison.Ordinal));
		Assert.All(
			BackupKeys.Export().Split(':')[1..],
			seed => Assert.DoesNotContain(_google.Requests, r => r.Body.Contains(seed, StringComparison.Ordinal)));
	}

	[Fact]
	public async Task AnIdentityTokenWithOnlyAUserIdStillNamesTheSignIn()
	{
		_google.TakesOver();
		var claims = JsonSerializer.SerializeToUtf8Bytes(new { user_id = "identity-uid", auth_time = 1_764_400_000 });

		await Client().EnrolAsync(TakingOver() with
		{
			FirebaseToken = "e30." + System.Buffers.Text.Base64Url.EncodeToString(claims) + ".signature",
		});

		Assert.True(Verifies(BackupKeys, $"takeover:{DeviceId}:identity-uid:1764400000", KeySignature()));
	}

	public static TheoryData<string, DeviceKeys?> TakeoversThatCanNotBeProved() => new()
	{
		{ "google-identity", BackupKeys },
		{ "e30.not-base64!.signature", BackupKeys },
		{ "e30.e30.signature", BackupKeys },
		{ Identity, null },
		{ Identity, DeviceKeys.Generate(signing: false) },
	};

	[Theory]
	[MemberData(nameof(TakeoversThatCanNotBeProved), DisableDiscoveryEnumeration = true)]
	public async Task ATakeoverThatCanNotBeProvedIsNotAskedForAndThePhoneEnrolsAsNew(string identity, DeviceKeys? keys)
	{
		_google.TakesOver();

		var result = await Client().EnrolAsync(TakingOver() with { FirebaseToken = identity, TakeOverKeys = keys });

		Assert.True(result.Succeeded);
		Assert.False(result.TookOver);
		Assert.DoesNotContain(_google.Requests, r => r.Url.Contains("takeOverDevice", StringComparison.Ordinal));

		AssertPublicKeys(NewKeys, JsonDocument.Parse(_google.Only("/enrol").Body).RootElement.GetProperty("data"));
	}

	[Fact]
	public void AnEnrolmentRequestNeverPrintsItsSecrets()
	{
		var printed = (TakingOver() with { Password = "hunter2-password" }).ToString();

		Assert.Contains(DeviceId, printed, StringComparison.Ordinal);
		Assert.DoesNotContain("hunter2-password", printed, StringComparison.Ordinal);
		Assert.DoesNotContain("principle-keys", printed, StringComparison.Ordinal);
	}

	private string KeySignature() =>
		JsonDocument.Parse(_google.Only("/takeOverDevice").Body).RootElement.GetProperty("data").GetProperty("keySignature").GetString()!;

	private static bool Verifies(DeviceKeys keys, string statement, string signature) => MlDsa65.Verify(
		Encoding.UTF8.GetBytes(statement),
		Convert.FromBase64String(signature),
		Convert.FromBase64String(keys.SigningPublicKey!));

	private static void AssertPublicKeys(DeviceKeys keys, JsonElement data)
	{
		Assert.Equal(keys.KemPublicKey, data.GetProperty("kemPublicKey").GetString());
		Assert.Equal(keys.SigningPublicKey, data.GetProperty("signingPublicKey").GetString());
	}

	private static string IdentityJwt(string uid, long authTime)
	{
		var claims = JsonSerializer.SerializeToUtf8Bytes(new { sub = uid, user_id = uid, auth_time = authTime });

		return "e30." + System.Buffers.Text.Base64Url.EncodeToString(claims) + ".signature";
	}

	private static EnrolmentRequest TakingOver() => new()
	{
		FirebaseToken = Identity,
		Keys = NewKeys,
		Platform = "ios",
		Label = "New phone",
		PushToken = "push",
		TakeOverDeviceId = DeviceId,
		TakeOverKeys = BackupKeys,
	};

	[Fact]
	public async Task AnEnrolmentStillWorksWhenWordPressCanNotSayTheName()
	{
		_google.Enrols();

		var result = await Client().EnrolAsync(new EnrolmentRequest { FirebaseToken = "x", Keys = NewKeys, Platform = "ios" });

		Assert.True(result.Succeeded);
		Assert.Equal(string.Empty, result.Session!.MemberName);
	}

	[Fact]
	public async Task APasswordGoesOnlyToFellowship()
	{
		_google.Enrols();
		_google.Routes["/auth/identity/password"] = _ => FakeGoogle.Json("""{"token":"pw-custom"}""");
		_google.Routes["signInWithCustomToken"] = request => request.Body.Contains("pw-custom", StringComparison.Ordinal)
			? FakeGoogle.Json($$$$$$"""{"idToken":"pw-identity","refreshToken":"pw-refresh","expiresIn":"3600"}""")
			: FakeGoogle.Json($$$$$$"""{"idToken":"{{{{{{IdToken}}}}}}","refreshToken":"{{{{{{RefreshToken}}}}}}","expiresIn":"3600"}""");

		var result = await Client().EnrolAsync(new EnrolmentRequest
		{
			Email = "dave@example.org",
			Password = "correct horse battery",
			Keys = NewKeys,
			Platform = "android",
		});

		Assert.True(result.Succeeded);
		Assert.Equal("Bearer pw-identity", _google.Only("/enrol").Authorization);
		Assert.Equal(["pw-identity"], _site.MemberAskedWith);

		var carrying = _google.Requests.Where(r => r.Body.Contains("correct horse", StringComparison.Ordinal)).ToList();
		Assert.Single(carrying);
		Assert.StartsWith("https://aa-bristol.org/wp-json/fellowship/v1/auth/identity/password", carrying[0].Url, StringComparison.Ordinal);
	}

	[Fact]
	public async Task ARefusedPasswordSaysWhatFellowshipSaid()
	{
		_google.Routes["/auth/identity/password"] = _ => new FakeReply(
			HttpStatusCode.Unauthorized,
			"""{"code":"fellowship_bad_credentials","message":"That address and password do not match."}""");

		var result = await Client().EnrolAsync(new EnrolmentRequest { Email = "a@b.c", Password = "nope", Keys = NewKeys, Platform = "android" });

		Assert.Equal("That address and password do not match.", result.Error);
		Assert.DoesNotContain(_google.Requests, r => r.Url.Contains("/enrol", StringComparison.Ordinal));
	}

	[Fact]
	public async Task AppleIsGivenTheHashAndFirebaseTheRawNonce()
	{
		var start = await Client().StartSignInAsync("apple");

		Assert.NotNull(start);
		Assert.Equal(
			Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(start.State))),
			start.Nonce);

		_google.Enrols();
		_google.Routes["signInWithIdp"] = _ => FakeGoogle.Json("""{"idToken":"apple-identity","refreshToken":"r","expiresIn":"3600"}""");

		await Client().EnrolAsync(new EnrolmentRequest { IdToken = "apple-token", State = start.State, Keys = NewKeys, Platform = "ios" });

		var postBody = JsonDocument.Parse(_google.Only("signInWithIdp").Body).RootElement.GetProperty("postBody").GetString();
		Assert.Contains("id_token=apple-token", postBody, StringComparison.Ordinal);
		Assert.Contains("providerId=apple.com", postBody, StringComparison.Ordinal);
		Assert.Contains("nonce=" + start.State, postBody, StringComparison.Ordinal);
		Assert.Equal("Bearer apple-identity", _google.Only("/enrol").Authorization);
	}

	[Fact]
	public async Task GoogleHasNoBrowserFlowHere() =>
		Assert.Null(await Client().StartSignInAsync("google"));

	[Fact]
	public async Task NoCredentialAtAllAsksNothingOfAnybody()
	{
		var result = await Client().EnrolAsync(new EnrolmentRequest { Keys = NewKeys, Platform = "android" });

		Assert.False(result.Succeeded);
		Assert.Empty(_google.Requests);
	}

	[Fact]
	public async Task ABuildWithNoFirebaseConfigurationSaysSoRatherThanFailingOddly()
	{
		var client = new FirebaseFellowshipClient(
			new HttpClient(_google),
			new FirebaseConfiguration(),
			new FellowshipConfiguration { BaseUrl = "https://aa-bristol.org" },
			_site);

		var result = await client.EnrolAsync(new EnrolmentRequest { FirebaseToken = "x", Keys = NewKeys, Platform = "android" });

		Assert.Contains("no Firebase configuration", result.Error, StringComparison.Ordinal);
		Assert.Empty(_google.Requests);
	}

	[Fact]
	public void TheApiKeyIsReadWhenFirstNeededAndOnlyOnce()
	{
		var reads = 0;
		var configuration = new FirebaseConfiguration
		{
			ApiKeySource = () =>
			{
				reads++;
				return "from-the-platform";
			},
		};

		Assert.Equal(0, reads);
		Assert.Equal("from-the-platform", configuration.ApiKey);
		Assert.True(configuration.IsConfigured);
		Assert.Equal(1, reads);
	}

	[Fact]
	public async Task FreedomIsGivenTheIdTokenAndNeverTheRefreshToken()
	{
		_google.SignedIn();

		Assert.Equal(IdToken, await Client().SessionProofAsync(RefreshToken));
	}

	[Fact]
	public async Task NoProofIsEmptyRatherThanAnException()
	{
		_google.Throws = new HttpRequestException("offline");

		Assert.Equal(string.Empty, await Client().SessionProofAsync(RefreshToken));
	}

	[Fact]
	public async Task ARefusedEnrolmentSaysWhatTheFunctionSaid()
	{
		_google.Routes["/enrol"] = _ => new FakeReply(
			HttpStatusCode.Forbidden,
			"""{"error":{"status":"PERMISSION_DENIED","message":"That address does not match a member record.","details":{"reason":"fellowship_not_a_member"}}}""");

		var result = await Client().EnrolAsync(new EnrolmentRequest { FirebaseToken = "x", Keys = NewKeys, Platform = "android" });

		Assert.Equal("That address does not match a member record.", result.Error);
	}

	[Fact]
	public async Task TheIdTokenIsFetchedOnceAndHeld()
	{
		_google.SignedIn();
		_google.InboxAnswers("""[{"readTime":"2026-11-06T00:00:00Z"}]""");

		var client = Client();
		await client.FetchInboxAsync(RefreshToken, 0);
		await client.FetchInboxAsync(RefreshToken, 0);

		Assert.Equal(2, _google.Requests.Count(r => r.Url.Contains(":runQuery", StringComparison.Ordinal)));

		var refresh = _google.Only("securetoken");
		Assert.Contains("grant_type=refresh_token", refresh.Body, StringComparison.Ordinal);
		Assert.Contains("refresh_token=" + RefreshToken, refresh.Body, StringComparison.Ordinal);
		Assert.All(
			_google.Requests.Where(r => r.Url.Contains(":runQuery", StringComparison.Ordinal)),
			r => Assert.Equal("Bearer " + IdToken, r.Authorization));
	}

	[Fact]
	public async Task ATokenAboutToExpireIsFetchedAgain()
	{
		_google.SignedIn(expiresIn: 60);
		_google.InboxAnswers("[]");

		var client = Client();
		await client.FetchInboxAsync(RefreshToken, 0);
		await client.FetchInboxAsync(RefreshToken, 0);

		Assert.Equal(2, _google.Requests.Count(r => r.Url.Contains("securetoken", StringComparison.Ordinal)));
	}

	[Theory]
	[InlineData(HttpStatusCode.BadRequest, """{"error":{"message":"TOKEN_EXPIRED"}}""", FellowshipFailure.Unauthenticated)]
	[InlineData(HttpStatusCode.BadRequest, """{"error":{"message":"USER_DISABLED"}}""", FellowshipFailure.Unauthenticated)]
	[InlineData(HttpStatusCode.BadRequest, """{"error":{"message":"USER_NOT_FOUND"}}""", FellowshipFailure.Unauthenticated)]
	[InlineData(HttpStatusCode.BadRequest, """{"error":{"message":"INVALID_REFRESH_TOKEN"}}""", FellowshipFailure.Unauthenticated)]
	[InlineData(HttpStatusCode.BadRequest, """{"error":{"message":"QUOTA_EXCEEDED"}}""", FellowshipFailure.Server)]
	[InlineData(HttpStatusCode.ServiceUnavailable, "<html>", FellowshipFailure.Server)]
	public async Task OnlyAFinishedTokenSignsThePhoneOut(HttpStatusCode status, string body, FellowshipFailure expected)
	{
		_google.Routes["securetoken"] = _ => new FakeReply(status, body);

		var page = await Client().FetchInboxAsync(RefreshToken, 0);

		Assert.False(page.Succeeded);
		Assert.Equal(expected, page.Failure);
	}

	[Theory]
	[InlineData(HttpStatusCode.Forbidden, FellowshipFailure.Unauthenticated)]
	[InlineData(HttpStatusCode.Unauthorized, FellowshipFailure.Unauthenticated)]
	[InlineData(HttpStatusCode.ServiceUnavailable, FellowshipFailure.Server)]
	public async Task WhatTheRulesAnswerDecidesWhatAFailedFetchMeans(HttpStatusCode status, FellowshipFailure expected)
	{
		_google.SignedIn();
		_google.Routes[":runQuery"] = _ => new FakeReply(status, """{"error":{"message":"Missing or insufficient permissions."}}""");

		var page = await Client().FetchInboxAsync(RefreshToken, 0);

		Assert.False(page.Succeeded);
		Assert.Equal(expected, page.Failure);
	}

	[Fact]
	public async Task NoNetworkIsNeitherARefusalNorAnException()
	{
		_google.Throws = new HttpRequestException("offline");

		var page = await Client().FetchInboxAsync(RefreshToken, 0);

		Assert.False(page.Succeeded);
		Assert.Equal(FellowshipFailure.Network, page.Failure);
	}

	[Fact]
	public async Task TheInboxLooksBehindItsMarkForLateArrivals()
	{
		_google.SignedIn();
		_google.InboxAnswers("[]");

		await Client().FetchInboxAsync(RefreshToken, MessageId);

		var query = _google.Only($"/devices/{DeviceId}:runQuery");
		var structured = JsonDocument.Parse(query.Body).RootElement.GetProperty("structuredQuery");
		var filter = structured.GetProperty("where").GetProperty("fieldFilter");

		Assert.Equal("inbox", structured.GetProperty("from")[0].GetProperty("collectionId").GetString());
		Assert.Equal("seq", filter.GetProperty("field").GetProperty("fieldPath").GetString());
		Assert.Equal("GREATER_THAN", filter.GetProperty("op").GetString());
		Assert.Equal(
			(MessageId - FirebaseInbox.LateArrivalOverlap).ToString(System.Globalization.CultureInfo.InvariantCulture),
			filter.GetProperty("value").GetProperty("integerValue").GetString());
	}

	[Fact]
	public void TheLookBehindCoversAnIdTheServerWouldStillAccept()
	{
		// Functions' ID_WINDOW_MILLISECONDS is ten minutes.
		Assert.True(FirebaseInbox.LateArrivalOverlap >= 10 * 60 * 1000 * 1024L);
	}

	[Fact]
	public async Task InboxRowsBecomeEnvelopes()
	{
		_google.SignedIn();
		_google.InboxAnswers($$$$$$"""
			[
				{"document":{"name":"x/inbox/{{{{{{MessageId}}}}}}","fields":{"v":{"integerValue":"1"},"c":{"stringValue":"cipher"},"p":{"stringValue":"sealed"},"seq":{"integerValue":"{{{{{{MessageId}}}}}}"},"senderMemberId":{"integerValue":"8"}}}},
				{"document":{"name":"x/inbox/2","fields":{"seq":{"integerValue":"2"}}}}
			]
			""");

		var page = await Client().FetchInboxAsync(RefreshToken, 0);

		var envelope = Assert.Single(page.Messages);
		Assert.Equal(MessageId, envelope.Id);
		Assert.Equal(new Envelope(1, "cipher", "sealed"), envelope.Envelope);
		Assert.Equal(8, envelope.SenderMemberId);
		Assert.False(page.More);
	}

	[Fact]
	public async Task AFullPageInsideTheLookBehindDoesNotStopThePoll()
	{
		_google.SignedIn();

		var overlapStart = MessageId - FirebaseInbox.LateArrivalOverlap;
		var pages = new Queue<string>([InboxRows(overlapStart + 1, FirebaseInbox.InboxPageSize), InboxRows(MessageId + 1, 3)]);
		_google.Routes[":runQuery"] = _ => FakeGoogle.Json(pages.Dequeue());

		var page = await Client().FetchInboxAsync(RefreshToken, MessageId);

		Assert.Equal(FirebaseInbox.InboxPageSize + 3, page.Messages.Count);
		Assert.False(page.More);
	}

	[Fact]
	public async Task AFullPagePastTheMarkSaysThereIsMore()
	{
		_google.SignedIn();
		_google.InboxAnswers(InboxRows(MessageId + 1, FirebaseInbox.InboxPageSize));

		var page = await Client().FetchInboxAsync(RefreshToken, MessageId);

		Assert.True(page.More);
	}

	[Fact]
	public async Task OneMessageIsReadFromThisPhonesInbox()
	{
		_google.SignedIn();
		_google.Routes["/inbox/"] = _ => FakeGoogle.Json(
			$$$$$$"""{"name":"x","fields":{"v":{"integerValue":"1"},"c":{"stringValue":"cipher"},"p":{"stringValue":"sealed"},"seq":{"integerValue":"{{{{{{MessageId}}}}}}"},"senderMemberId":{"integerValue":"8"}}}""");

		var fetched = await Client().FetchMessageAsync(RefreshToken, MessageId);

		Assert.Equal(new SealedMessage { Id = MessageId, Envelope = new Envelope(1, "cipher", "sealed"), SenderMemberId = 8 }, fetched.Message);
		Assert.False(fetched.Gone);

		var read = _google.Only("/inbox/");
		Assert.Equal("GET", read.Method);
		Assert.StartsWith("https://firestore.googleapis.com/", read.Url, StringComparison.Ordinal);
		Assert.EndsWith($"/documents/devices/{DeviceId}/inbox/{MessageId}", read.Url, StringComparison.Ordinal);
		Assert.Equal("Bearer " + IdToken, read.Authorization);
		Assert.Empty(read.Body);
	}

	[Theory]
	[InlineData(HttpStatusCode.NotFound, true)]
	[InlineData(HttpStatusCode.Forbidden, false)]
	[InlineData(HttpStatusCode.ServiceUnavailable, false)]
	public async Task OnlyAMessageTheServerDoesNotHaveIsGone(HttpStatusCode status, bool gone)
	{
		_google.SignedIn();
		_google.Routes["/inbox/"] = _ => new FakeReply(status, "{}");

		Assert.Equal(new InboxMessage { Gone = gone }, await Client().FetchMessageAsync(RefreshToken, MessageId));
	}

	[Fact]
	public async Task AConnectionThatDropsDuringAPollIsTheNetwork()
	{
		_google.SignedIn();
		_google.ThrowsFor = ":runQuery";
		_google.Throws = new WebException("unexpected end of stream");

		var page = await Client().FetchInboxAsync(RefreshToken, 0);

		Assert.Equal(FellowshipFailure.Network, page.Failure);
	}

	[Fact]
	public async Task AMessageIsNotGoneBecauseThePhoneIsOffline()
	{
		_google.SignedIn();
		_google.ThrowsFor = "/inbox/";
		_google.Throws = new HttpRequestException("offline");

		Assert.Equal(new InboxMessage(), await Client().FetchMessageAsync(RefreshToken, MessageId));
	}

	[Fact]
	public async Task ReadingWritesOnlyThisMembersReceipt()
	{
		_google.SignedIn();
		_google.Routes["/receipts/"] = _ => FakeGoogle.Json("{}");

		Assert.True(await Client().MarkReadAsync(RefreshToken, MessageId));

		var write = _google.Only("/receipts/");
		Assert.Equal("PATCH", write.Method);
		Assert.Contains($"/messages/{MessageId}/receipts/{MemberId}?updateMask.fieldPaths=readAt", write.Url, StringComparison.Ordinal);

		var fields = JsonDocument.Parse(write.Body).RootElement.GetProperty("fields");
		Assert.True(fields.GetProperty("readAt").TryGetProperty("timestampValue", out _));
	}

	[Fact]
	public async Task ReceiptsTheRulesRefuseCountAsAccepted()
	{
		// A message already swept. Answering false would ask about it for ever.
		_google.SignedIn();
		_google.Routes["/receipts/"] = _ => new FakeReply(HttpStatusCode.Forbidden, "{}");

		Assert.True(await Client().MarkReceivedAsync(RefreshToken, [1, 2, 3]));
		Assert.Equal(3, _google.Requests.Count(r => r.Url.Contains("/receipts/", StringComparison.Ordinal)));
	}

	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public async Task ReceiptsThatDidNotArriveAreTriedAgain(bool outage)
	{
		_google.SignedIn();

		if (outage)
		{
			_google.Routes["/receipts/"] = _ => new FakeReply(HttpStatusCode.ServiceUnavailable, "{}");
		}
		else
		{
			_google.ThrowsFor = "/receipts/";
			_google.Throws = new HttpRequestException("offline");
		}

		Assert.False(await Client().MarkReceivedAsync(RefreshToken, [1, 2]));
	}

	[Fact]
	public async Task ReceiptsComeFromTheMessagesThisMemberSent()
	{
		_google.SignedIn();
		_google.Routes["documents:runQuery"] = _ => FakeGoogle.Json($$$$$$"""
			[
				{"document":{"name":"projects/p/databases/(default)/documents/messages/{{{{{{MessageId}}}}}}","fields":{"recipientCount":{"integerValue":"3"},"receivedCount":{"integerValue":"2"},"readCount":{"integerValue":"1"}}}},
				{"document":{"name":"projects/p/databases/(default)/documents/messages/{{{{{{MessageId + 1}}}}}}","fields":{"recipientCount":{"integerValue":"9"}}}}
			]
			""");

		var receipts = await Client().FetchReceiptsAsync(RefreshToken, [MessageId, MessageId + 2]);

		Assert.Equal(new MessageReceipt(MessageId, 3, 2, 1), Assert.Single(receipts!));

		var filters = JsonDocument.Parse(_google.Only("documents:runQuery").Body).RootElement
			.GetProperty("structuredQuery").GetProperty("where").GetProperty("compositeFilter").GetProperty("filters");

		Assert.Equal("senderMemberId", filters[0].GetProperty("fieldFilter").GetProperty("field").GetProperty("fieldPath").GetString());
		Assert.Equal("7", filters[0].GetProperty("fieldFilter").GetProperty("value").GetProperty("integerValue").GetString());
		Assert.EndsWith($"/documents/messages/{MessageId}", filters[1].GetProperty("fieldFilter").GetProperty("value").GetProperty("referenceValue").GetString(), StringComparison.Ordinal);
	}

	[Fact]
	public async Task ReceiptsThatCouldNotBeAskedForAreNotAnEmptyAnswer()
	{
		_google.SignedIn();
		_google.Routes["documents:runQuery"] = _ => new FakeReply(HttpStatusCode.ServiceUnavailable, "{}");

		Assert.Null(await Client().FetchReceiptsAsync(RefreshToken, [MessageId]));
	}

	[Fact]
	public async Task DeviceChangesAreThisMembersNewestFirst()
	{
		_google.SignedIn();
		_google.Routes["documents:runQuery"] = _ => FakeGoogle.Json("""
			[
				{"document":{"name":"projects/p/databases/(default)/documents/deviceEvents/e2","fields":{
					"memberId":{"integerValue":"7"},"deviceId":{"stringValue":"d_new"},"kind":{"stringValue":"takeOver"},
					"actor":{"stringValue":"member"},"signInProvider":{"stringValue":"google.com"},"platform":{"stringValue":"ios"},
					"at":{"timestampValue":"2026-11-28T22:24:01.123456Z"},"keyProved":{"booleanValue":false}}}},
				{"document":{"name":"projects/p/databases/(default)/documents/deviceEvents/e1","fields":{
					"memberId":{"integerValue":"7"},"deviceId":{"stringValue":"d_abc"},"kind":{"stringValue":"adminRevoke"},
					"actor":{"stringValue":"site"},"signInProvider":{"nullValue":null},"platform":{"stringValue":"android"},
					"at":{"timestampValue":"2026-11-27T09:00:00Z"}}}}
			]
			""");

		var changes = await Client().FetchDeviceChangesAsync(RefreshToken);

		Assert.Equal(
			[
				new DeviceChange
				{
					Id = "e2",
					DeviceId = "d_new",
					Kind = "takeOver",
					Actor = "member",
					SignInProvider = "google.com",
					Platform = "ios",
					At = new DateTimeOffset(2026, 11, 28, 22, 24, 1, 123, TimeSpan.Zero).AddTicks(4560),
					KeyProved = false,
				},
				new DeviceChange
				{
					Id = "e1",
					DeviceId = "d_abc",
					Kind = "adminRevoke",
					Actor = "site",
					Platform = "android",
					At = new DateTimeOffset(2026, 11, 27, 9, 0, 0, TimeSpan.Zero),
				},
			],
			changes!);

		// The rules allow a list only when it asks for this device's own member.
		var query = JsonDocument.Parse(_google.Only("documents:runQuery").Body).RootElement.GetProperty("structuredQuery");
		var filter = query.GetProperty("where").GetProperty("fieldFilter");

		Assert.Equal("deviceEvents", query.GetProperty("from")[0].GetProperty("collectionId").GetString());
		Assert.Equal("memberId", filter.GetProperty("field").GetProperty("fieldPath").GetString());
		Assert.Equal("EQUAL", filter.GetProperty("op").GetString());
		Assert.Equal("7", filter.GetProperty("value").GetProperty("integerValue").GetString());
		Assert.Equal("at", query.GetProperty("orderBy")[0].GetProperty("field").GetProperty("fieldPath").GetString());
		Assert.Equal("DESCENDING", query.GetProperty("orderBy")[0].GetProperty("direction").GetString());
		Assert.Equal(50, query.GetProperty("limit").GetInt32());
	}

	[Theory]
	[InlineData(HttpStatusCode.Forbidden)]
	[InlineData(HttpStatusCode.ServiceUnavailable)]
	public async Task DeviceChangesThatCouldNotBeReadAreNotAnEmptyRecord(HttpStatusCode status)
	{
		_google.SignedIn();
		_google.Routes["documents:runQuery"] = _ => new FakeReply(status, "{}");

		Assert.Null(await Client().FetchDeviceChangesAsync(RefreshToken));
	}

	[Fact]
	public async Task NewFellowsAreThoseToWelcomeNewestFirst()
	{
		_google.SignedIn();
		_google.Routes["documents:runQuery"] = _ => FakeGoogle.Json("""
			[
				{"document":{"name":"projects/p/databases/(default)/documents/fellows/9","fields":{
					"memberId":{"integerValue":"9"},"joinedAt":{"timestampValue":"2026-12-04T11:00:00Z"},"welcome":{"booleanValue":true}}}},
				{"document":{"name":"projects/p/databases/(default)/documents/fellows/8","fields":{
					"memberId":{"integerValue":"8"},"joinedAt":{"timestampValue":"2026-12-04T10:00:00.5Z"},"welcome":{"booleanValue":true}}}},
				{"document":{"name":"projects/p/databases/(default)/documents/fellows/x","fields":{
					"welcome":{"booleanValue":true}}}}
			]
			""");

		var joined = await Client().FetchNewFellowsAsync(RefreshToken);

		// The last has no member and no time, so it can't be shown or addressed.
		Assert.Equal(
			[
				new NewFellow(9, new DateTimeOffset(2026, 12, 4, 11, 0, 0, TimeSpan.Zero)),
				new NewFellow(8, new DateTimeOffset(2026, 12, 4, 10, 0, 0, 500, TimeSpan.Zero)),
			],
			joined!);

		var query = JsonDocument.Parse(_google.Only("documents:runQuery").Body).RootElement.GetProperty("structuredQuery");
		var filter = query.GetProperty("where").GetProperty("fieldFilter");

		Assert.Equal("fellows", query.GetProperty("from")[0].GetProperty("collectionId").GetString());
		Assert.Equal("welcome", filter.GetProperty("field").GetProperty("fieldPath").GetString());
		Assert.Equal("EQUAL", filter.GetProperty("op").GetString());
		Assert.True(filter.GetProperty("value").GetProperty("booleanValue").GetBoolean());
		Assert.Equal("joinedAt", query.GetProperty("orderBy")[0].GetProperty("field").GetProperty("fieldPath").GetString());
		Assert.Equal("DESCENDING", query.GetProperty("orderBy")[0].GetProperty("direction").GetString());
		Assert.Equal(20, query.GetProperty("limit").GetInt32());
	}

	[Theory]
	[InlineData(HttpStatusCode.Forbidden)]
	[InlineData(HttpStatusCode.ServiceUnavailable)]
	public async Task NewFellowsThatCouldNotBeReadAreNotNobody(HttpStatusCode status)
	{
		_google.SignedIn();
		_google.Routes["documents:runQuery"] = _ => new FakeReply(status, "{}");

		Assert.Null(await Client().FetchNewFellowsAsync(RefreshToken));
	}

	[Fact]
	public async Task MessagesSentThroughFellowshipAreLeftOutOfTheReceiptsQuery()
	{
		// As text 999 sorts after 1835…, so starting from it would miss every
		// message actually held here.
		_google.SignedIn();
		_google.Routes["documents:runQuery"] = _ => FakeGoogle.Json($$$$$$"""
			[{"document":{"name":"x/messages/{{{{{{MessageId}}}}}}","fields":{"recipientCount":{"integerValue":"1"}}}}]
			""");

		var receipts = await Client().FetchReceiptsAsync(RefreshToken, [999, MessageId]);

		Assert.Equal(MessageId, Assert.Single(receipts!).Id);

		var filters = JsonDocument.Parse(_google.Only("documents:runQuery").Body).RootElement
			.GetProperty("structuredQuery").GetProperty("where").GetProperty("compositeFilter").GetProperty("filters");

		Assert.EndsWith($"/documents/messages/{MessageId}", filters[1].GetProperty("fieldFilter").GetProperty("value").GetProperty("referenceValue").GetString(), StringComparison.Ordinal);
	}

	[Fact]
	public async Task OnlyFellowshipsMessagesMeansNothingToAsk()
	{
		var receipts = await Client().FetchReceiptsAsync(RefreshToken, [999, 1000]);

		Assert.Empty(receipts!);
		Assert.Empty(_google.Requests);
	}

	[Fact]
	public async Task EachDeviceGetsItsOwnEnvelopeAndNoneOfItIsReadable()
	{
		var sue = Sealing.NewKeys();
		var ann = Sealing.NewKeys();

		_google.SignedIn();
		_site.Directory = new FellowshipDirectory { Members = [new DirectoryMember { Id = MemberId, Name = "Dave B" }] };
		_google.Resolves(MessageId, ("d_sue", sue), ("d_ann", ann));
		_google.Sends(MessageId);

		var result = await Client().SendAsync(RefreshToken, new SendRequest
		{
			Subject = "Secret subject",
			Body = "Secret body",
			MemberIds = [8, 9],
			Committees = ["steering"],
			AllGsrs = true,
			ReplyToId = 55,
		});

		Assert.True(result.Succeeded);
		Assert.Equal(MessageId, result.MessageId);
		Assert.Equal(2, result.Recipients);
		Assert.Equal(3, result.Addressed);

		Assert.DoesNotContain(_google.Requests, r => r.Body.Contains("Secret", StringComparison.Ordinal));

		var data = JsonDocument.Parse(_google.Only("/sendMessage").Body).RootElement.GetProperty("data");
		Assert.Equal(MessageId, data.GetProperty("id").GetInt64());
		Assert.Equal(8, data.GetProperty("memberIds")[0].GetInt64());
		Assert.Equal("steering", data.GetProperty("committees")[0].GetString());
		Assert.True(data.GetProperty("gsrs").GetBoolean());

		// The site vouched for the audience, asked as this device, and both Functions
		// are shown that statement.
		var (asked, audience) = Assert.Single(_site.AudienceAskedWith);
		Assert.Equal(IdToken, asked);
		Assert.Equal([8L, 9L], audience.MemberIds);
		Assert.Equal(AudienceAttestation + "-1", data.GetProperty("attestation").GetString());
		Assert.Equal(
			AudienceAttestation + "-1",
			JsonDocument.Parse(_google.Only("/resolveAudience").Body).RootElement.GetProperty("data").GetProperty("attestation").GetString());

		var envelopes = data.GetProperty("envelopes");
		Assert.Equal(2, envelopes.GetArrayLength());

		var opened = Opened(envelopes[1], ann);

		Assert.Equal("d_ann", envelopes[1].GetProperty("deviceId").GetString());
		Assert.NotNull(opened);
		Assert.Equal(MessageId, opened.Id);
		Assert.Equal("Secret subject", opened.Subject);
		Assert.Equal("Secret body", opened.Body);
		Assert.Equal("Dave B", opened.Sender);
		Assert.Equal(MemberId, opened.SenderId);
		Assert.Equal(55, opened.ReplyToId);
		Assert.Equal(1_835_000_000L, opened.CreatedAt);
		Assert.False(opened.IsRead);

		// Sealed to one device, so another's key doesn't open it.
		Assert.Null(Opened(envelopes[1], sue));
	}

	[Fact]
	public async Task AStaleAudienceIsResolvedAndSealedAgainOnce()
	{
		var sue = Sealing.NewKeys();

		_google.SignedIn();
		_site.Directory = new FellowshipDirectory { Members = [new DirectoryMember { Id = MemberId, Name = "Dave B" }] };
		_google.Resolves(MessageId, ("d_sue", sue));

		var answers = new Queue<FakeReply>([
			Refusal("fellowship_stale_audience", "Who this message reaches has changed."),
			FakeGoogle.Json($$$$$$"""{"result":{"id":{{{{{{MessageId}}}}}},"createdAt":1,"members":1,"reachable":1}}"""),
		]);
		_google.Routes["/sendMessage"] = _ => answers.Dequeue();

		var result = await Client().SendAsync(RefreshToken, new SendRequest { Subject = "s", Body = "b", MemberIds = [8] });

		Assert.True(result.Succeeded);
		Assert.Equal(2, _google.Requests.Count(r => r.Url.EndsWith("/resolveAudience", StringComparison.Ordinal)));

		// A fresh statement for the second go, carried to both its calls.
		Assert.Equal(2, _site.AudienceAskedWith.Count);

		string Carried(string function, int index) => JsonDocument.Parse(
			_google.Requests.Where(r => r.Url.EndsWith(function, StringComparison.Ordinal)).ElementAt(index).Body)
			.RootElement.GetProperty("data").GetProperty("attestation").GetString()!;

		Assert.Equal(AudienceAttestation + "-1", Carried("/resolveAudience", 0));
		Assert.Equal(AudienceAttestation + "-1", Carried("/sendMessage", 0));
		Assert.Equal(AudienceAttestation + "-2", Carried("/resolveAudience", 1));
		Assert.Equal(AudienceAttestation + "-2", Carried("/sendMessage", 1));
	}

	[Fact]
	public async Task AnAudienceTheSiteWillNotVouchForIsRefusedInItsOwnWords()
	{
		var sue = Sealing.NewKeys();

		_google.SignedIn();
		_site.Directory = new FellowshipDirectory { Members = [new DirectoryMember { Id = MemberId, Name = "Dave B" }] };
		_site.AudienceAnswer = Attestation.Refused("That committee does not take messages from Link.");
		_google.Resolves(MessageId, ("d_sue", sue));
		_google.Sends(MessageId);

		var result = await Client().SendAsync(RefreshToken, new SendRequest { Subject = "s", Body = "b", Committees = ["steering"] });

		Assert.Equal("That committee does not take messages from Link.", result.Error);
		Assert.DoesNotContain(_google.Requests, r => r.Url.EndsWith("/resolveAudience", StringComparison.Ordinal));
		Assert.DoesNotContain(_google.Requests, r => r.Url.EndsWith("/sendMessage", StringComparison.Ordinal));
	}

	[Fact]
	public async Task ASiteThatCanNotBeReachedWhileSendingSaysTheMessageWasNotSent()
	{
		var sue = Sealing.NewKeys();

		_google.SignedIn();
		_site.Directory = new FellowshipDirectory { Members = [new DirectoryMember { Id = MemberId, Name = "Dave B" }] };
		_site.AudienceAnswer = Attestation.NotReached("Could not reach the intergroup. Check your connection and try again.");
		_google.Resolves(MessageId, ("d_sue", sue));

		var result = await Client().SendAsync(RefreshToken, new SendRequest { Subject = "s", Body = "b", MemberIds = [8] });

		Assert.Equal("Could not reach the intergroup. The message has not been sent.", result.Error);
		Assert.DoesNotContain(_google.Requests, r => r.Url.EndsWith("/resolveAudience", StringComparison.Ordinal));
	}

	[Fact]
	public async Task AnAudienceStillStaleAfterTheRetryGivesUp()
	{
		var sue = Sealing.NewKeys();

		_google.SignedIn();
		_site.Directory = new FellowshipDirectory { Members = [new DirectoryMember { Id = MemberId, Name = "Dave B" }] };
		_google.Resolves(MessageId, ("d_sue", sue));
		_google.Routes["/sendMessage"] = _ => Refusal("fellowship_stale_audience", "Who this message reaches has changed.");

		var result = await Client().SendAsync(RefreshToken, new SendRequest { Subject = "s", Body = "b", MemberIds = [8] });

		Assert.False(result.Succeeded);
		Assert.Equal("Who this message reaches has changed.", result.Error);
		Assert.Equal(2, _google.Requests.Count(r => r.Url.EndsWith("/sendMessage", StringComparison.Ordinal)));
	}

	[Fact]
	public async Task OtherRefusedSendsAreNotRetried()
	{
		var sue = Sealing.NewKeys();

		_google.SignedIn();
		_site.Directory = new FellowshipDirectory { Members = [new DirectoryMember { Id = MemberId, Name = "Dave B" }] };
		_google.Resolves(MessageId, ("d_sue", sue));
		_google.Routes["/sendMessage"] = _ => Refusal("fellowship_rate_limited", "You have sent a lot of messages. Please wait.");

		var result = await Client().SendAsync(RefreshToken, new SendRequest { Subject = "s", Body = "b", MemberIds = [8] });

		Assert.Equal("You have sent a lot of messages. Please wait.", result.Error);
		Assert.Single(_google.Requests, r => r.Url.EndsWith("/sendMessage", StringComparison.Ordinal));
	}

	[Fact]
	public async Task NobodyReachableIsSaidBeforeAnythingIsSealed()
	{
		_google.SignedIn();
		_site.Directory = new FellowshipDirectory { Members = [new DirectoryMember { Id = MemberId, Name = "Dave B" }] };
		_google.Routes["/resolveAudience"] = _ => FakeGoogle.Json($$$$$$"""{"result":{"id":{{{{{{MessageId}}}}}},"devices":[],"members":2,"reachable":0}}""");

		var result = await Client().SendAsync(RefreshToken, new SendRequest { Subject = "s", Body = "b", MemberIds = [8] });

		Assert.Contains("have Link", result.Error, StringComparison.Ordinal);
		Assert.DoesNotContain(_google.Requests, r => r.Url.EndsWith("/sendMessage", StringComparison.Ordinal));
	}

	[Theory]
	[InlineData(6_000, true)] // Too long for a push, which points to it instead.
	[InlineData(60_000, false)]
	[InlineData(600_000, false)] // Too long to seal at all.
	public async Task AMessageIsRefusedOnlyWhenTheServerWouldNotTakeIt(int bytes, bool sent)
	{
		_google.SignedIn();
		_site.Directory = new FellowshipDirectory { Members = [new DirectoryMember { Id = MemberId, Name = "Dave B" }] };
		_google.Resolves(MessageId, ("d_sue", Sealing.NewKeys()));
		_google.Sends(MessageId);

		// Random, so that gzip can't shrink it.
		var body = Convert.ToBase64String(RandomNumberGenerator.GetBytes(bytes));

		var result = await Client().SendAsync(RefreshToken, new SendRequest { Subject = "s", Body = body, MemberIds = [8] });

		Assert.Equal(sent, result.Succeeded);
		Assert.Equal(sent, _google.Requests.Any(r => r.Url.EndsWith("/sendMessage", StringComparison.Ordinal)));

		if (!sent)
		{
			Assert.Contains("too long", result.Error, StringComparison.Ordinal);
		}
	}

	[Fact]
	public async Task ADeviceWhoseKeyIsNotOneStopsTheSend()
	{
		_google.SignedIn();
		_site.Directory = new FellowshipDirectory { Members = [new DirectoryMember { Id = MemberId, Name = "Dave B" }] };
		_google.Routes["/resolveAudience"] = _ => FakeGoogle.Json(
			$$$"""{"result":{"id":{{{MessageId}}},"devices":[{"deviceId":"d_sue","memberId":8,"kemPublicKey":"not a key"}],"members":1,"reachable":1}}""");

		var result = await Client().SendAsync(RefreshToken, new SendRequest { Subject = "s", Body = "b", MemberIds = [8] });

		Assert.Equal("The message could not be sent.", result.Error);
		Assert.DoesNotContain(_google.Requests, r => r.Url.EndsWith("/sendMessage", StringComparison.Ordinal));
	}

	[Fact]
	public async Task SendingNeedsWordPressToSayWhoTheSenderIs()
	{
		_google.SignedIn();

		var result = await Client().SendAsync(RefreshToken, new SendRequest { Subject = "s", Body = "b", MemberIds = [8] });

		Assert.Contains("not been sent", result.Error, StringComparison.Ordinal);
		Assert.DoesNotContain(_google.Requests, r => r.Url.EndsWith("/resolveAudience", StringComparison.Ordinal));
	}

	[Fact]
	public async Task AMemberTheDirectoryDoesNotListSealsNoName()
	{
		var sue = Sealing.NewKeys();

		_google.SignedIn();
		_site.Directory = new FellowshipDirectory { Members = [new DirectoryMember { Id = 99, Name = "Somebody else" }] };
		_google.Resolves(MessageId, ("d_sue", sue));
		_google.Sends(MessageId);

		var result = await Client().SendAsync(RefreshToken, new SendRequest { Subject = "s", Body = "b", MemberIds = [8] });

		Assert.True(result.Succeeded);

		var envelope = JsonDocument.Parse(_google.Only("/sendMessage").Body).RootElement.GetProperty("data").GetProperty("envelopes")[0];
		var opened = Opened(envelope, sue);

		Assert.Equal(string.Empty, opened!.Sender);
	}

	[Fact]
	public async Task ThePushTokenAndAKeyFaultAreWrittenToThisDeviceOnly()
	{
		_google.SignedIn();
		_google.Routes[$"/devices/{DeviceId}?"] = _ => FakeGoogle.Json("{}");

		var client = Client();
		Assert.True(await client.UpdatePushTokenAsync(RefreshToken, "fcm-token"));
		Assert.True(await client.ReportKeyFaultAsync(RefreshToken));

		var writes = _google.Requests.Where(r => r.Method == "PATCH").ToList();
		Assert.EndsWith("updateMask.fieldPaths=pushToken", writes[0].Url, StringComparison.Ordinal);
		Assert.Equal("fcm-token", JsonDocument.Parse(writes[0].Body).RootElement.GetProperty("fields").GetProperty("pushToken").GetProperty("stringValue").GetString());
		Assert.EndsWith("updateMask.fieldPaths=keyFault", writes[1].Url, StringComparison.Ordinal);
		Assert.True(JsonDocument.Parse(writes[1].Body).RootElement.GetProperty("fields").GetProperty("keyFault").GetProperty("booleanValue").GetBoolean());
	}

	[Fact]
	public async Task ReplacingAKeyProvesWhoIsHoldingThePhone()
	{
		_google.SignedIn();
		_google.Routes["/replaceKey"] = _ => FakeGoogle.Json($$$$$$"""{"result":{"deviceId":"{{{{{{DeviceId}}}}}}"}}""");

		var result = await Client().RotateKeyAsync(RefreshToken, new RotateKeyRequest { FirebaseToken = "google-identity" }, NewKeys);

		Assert.True(result.Succeeded);

		var call = _google.Only("/replaceKey");
		Assert.Equal("Bearer google-identity", call.Authorization);

		var data = JsonDocument.Parse(call.Body).RootElement.GetProperty("data");
		Assert.Equal(DeviceId, data.GetProperty("deviceId").GetString());
		AssertPublicKeys(NewKeys, data);
		Assert.Equal(["google-identity"], _site.MemberAskedWith);
		Assert.Equal(MemberAttestation, data.GetProperty("attestation").GetString());
	}

	[Fact]
	public async Task AKeyIsNotReplacedWithoutTheSiteVouching()
	{
		_google.SignedIn();
		_google.Routes["/replaceKey"] = _ => FakeGoogle.Json($$$$$$"""{"result":{"deviceId":"{{{{{{DeviceId}}}}}}"}}""");
		_site.MemberAnswer = Attestation.Refused("Sign in as the member this phone belongs to.");

		var result = await Client().RotateKeyAsync(RefreshToken, new RotateKeyRequest { FirebaseToken = "google-identity" }, NewKeys);

		Assert.Equal("Sign in as the member this phone belongs to.", result.Error);
		Assert.DoesNotContain(_google.Requests, r => r.Url.Contains("/replaceKey", StringComparison.Ordinal));
	}

	[Fact]
	public async Task ARefusedKeyReplacementSaysWhy()
	{
		_google.SignedIn();
		_google.Routes["/replaceKey"] = _ => Refusal("fellowship_not_a_member", "Sign in as the member this phone belongs to.");

		var result = await Client().RotateKeyAsync(RefreshToken, new RotateKeyRequest { FirebaseToken = "x" }, NewKeys);

		Assert.Equal("Sign in as the member this phone belongs to.", result.Error);
	}

	[Fact]
	public async Task SigningOutForgetsTheToken()
	{
		_google.SignedIn();
		_google.Routes["/signOut"] = _ => FakeGoogle.Json("""{"result":{}}""");
		_google.InboxAnswers("[]");

		var client = Client();

		Assert.True(await client.SignOutAsync(RefreshToken));
		Assert.Equal("Bearer " + IdToken, _google.Only("/signOut").Authorization);

		await client.FetchInboxAsync(RefreshToken, 0);

		Assert.Equal(2, _google.Requests.Count(r => r.Url.Contains("securetoken", StringComparison.Ordinal)));
	}

	[Fact]
	public async Task TheDirectoryIsWordPressesAskedAsThisDevice()
	{
		_google.SignedIn();
		_site.Directory = new FellowshipDirectory { Members = [new DirectoryMember { Id = 8, Name = "Sue" }] };

		var directory = await Client().FetchDirectoryAsync(RefreshToken);

		Assert.Equal("Sue", Assert.Single(directory.Members).Name);
		Assert.Equal(IdToken, _site.DirectoryAskedWith);
	}

	private static readonly Dictionary<string, string> AppHeaders = new(StringComparer.Ordinal)
	{
		["X-Android-Package"] = "org.thebleedingdeacons.intergroup.link",
		["X-Android-Cert"] = "C0D04DED4B490C0D5805377F130F88E43D106532",
	};

	[Fact]
	public async Task SigningInSaysWhichAppIsUsingTheKey()
	{
		// Google refuses a key restricted to the app when a call doesn't say which app it
		// is, and that refusal stopped every sign-in.
		_google.Enrols();

		await Client().EnrolAsync(new EnrolmentRequest { FirebaseToken = "google-identity", Keys = NewKeys, Platform = "android" });

		var signIn = _google.Only("signInWithCustomToken");
		Assert.Equal("org.thebleedingdeacons.intergroup.link", signIn.Headers["X-Android-Package"]);
		Assert.Equal("C0D04DED4B490C0D5805377F130F88E43D106532", signIn.Headers["X-Android-Cert"]);
	}

	[Fact]
	public async Task RefreshingATokenSaysWhichAppIsUsingTheKey()
	{
		_google.SignedIn();

		await Client().SessionProofAsync(RefreshToken);

		var refresh = _google.Only("securetoken");
		Assert.Equal("org.thebleedingdeacons.intergroup.link", refresh.Headers["X-Android-Package"]);
		Assert.Equal("C0D04DED4B490C0D5805377F130F88E43D106532", refresh.Headers["X-Android-Cert"]);
	}

	[Fact]
	public async Task ThePasswordSignInSaysWhichAppIsUsingTheKey()
	{
		_google.Enrols();
		_google.Routes["/auth/identity/password"] = _ => FakeGoogle.Json("""{"token":"pw-custom"}""");

		await Client().EnrolAsync(new EnrolmentRequest { Email = "a@example.org", Password = "pw", Keys = NewKeys, Platform = "android" });

		Assert.All(
			_google.Requests.Where(r => r.Url.Contains("signInWithCustomToken", StringComparison.Ordinal)),
			r => Assert.Equal("org.thebleedingdeacons.intergroup.link", r.Headers["X-Android-Package"]));
	}

	[Fact]
	public async Task NothingButGoogleIsToldWhichAppIsCalling()
	{
		// The site and the Functions aren't Google's key checks, and have no need of it.
		_google.Enrols();

		await Client().EnrolAsync(new EnrolmentRequest { FirebaseToken = "google-identity", Keys = NewKeys, Platform = "android" });

		Assert.DoesNotContain("X-Android-Cert", _google.Only("/enrol").Headers.Keys);
	}

	[Fact]
	public void WhichAppIsAskedOnceAndOnlyWhenNeeded()
	{
		var reads = 0;
		var configuration = new FirebaseConfiguration
		{
			ClientHeadersSource = () =>
			{
				reads++;
				return AppHeaders;
			},
		};

		Assert.Equal(0, reads);
		Assert.Equal(AppHeaders, configuration.ClientHeaders);
		Assert.Equal(AppHeaders, configuration.ClientHeaders);
		Assert.Equal(1, reads);
	}

	[Fact]
	public void WithNothingToSayNoHeadersAreSent()
	{
		Assert.Empty(new FirebaseConfiguration().ClientHeaders);
	}

	private FirebaseFellowshipClient Client() => new(
		new HttpClient(_google),
		new FirebaseConfiguration { ApiKey = "api-key", ClientHeadersSource = () => AppHeaders },
		new FellowshipConfiguration { BaseUrl = "https://aa-bristol.org" },
		_site);

	private static FakeReply Refusal(string reason, string message) => new(
		HttpStatusCode.BadRequest,
		JsonSerializer.Serialize(new { error = new { status = "FAILED_PRECONDITION", message, details = new { reason } } }));

	/// <summary>One of the envelopes sent, opened by a phone.</summary>
	private static LinkMessage? Opened(JsonElement envelope, DeviceKeys keys) => MessageEnvelope.Open(
		new Envelope(
			envelope.GetProperty("v").GetInt32(),
			envelope.GetProperty("c").GetString()!,
			envelope.GetProperty("p").GetString()!),
		keys);

	private static string InboxRows(long first, int count) =>
		"[" + string.Join(',', Enumerable.Range(0, count).Select(i =>
			$$$$$$"""{"document":{"fields":{"v":{"integerValue":"1"},"c":{"stringValue":"c"},"p":{"stringValue":"p"},"seq":{"integerValue":"{{{{{{first + i}}}}}}"},"senderMemberId":{"integerValue":"8"}}}}""")) + "]";

	private static string Jwt(string deviceId, long memberId)
	{
		var claims = JsonSerializer.SerializeToUtf8Bytes(new { sub = deviceId, memberId, kind = "device" });

		return "e30." + System.Buffers.Text.Base64Url.EncodeToString(claims) + ".signature";
	}

	private sealed record FakeRequest(string Method, string Url, string Authorization, string Body)
	{
		public Dictionary<string, string> Headers { get; init; } = new(StringComparer.OrdinalIgnoreCase);
	}

	private sealed record FakeReply(HttpStatusCode Status, string Body);

	/// <summary>Answers by the first route whose text is in the URL. An unrouted request is a 404.</summary>
	private sealed class FakeGoogle : HttpMessageHandler
	{
		private readonly Lock _gate = new();

		public Dictionary<string, Func<FakeRequest, FakeReply>> Routes { get; } = [];

		public List<FakeRequest> Requests { get; } = [];

		public Exception? Throws { get; set; }

		public string ThrowsFor { get; set; } = string.Empty;

		public static FakeReply Json(string body) => new(HttpStatusCode.OK, body);

		public FakeRequest Only(string urlPart) =>
			Assert.Single(Requests, r => r.Url.Contains(urlPart, StringComparison.Ordinal));

		public void SignedIn(int expiresIn = 3600) =>
			Routes["securetoken"] = _ => Json($$$$$$"""{"id_token":"{{{{{{IdToken}}}}}}","refresh_token":"{{{{{{RefreshToken}}}}}}","expires_in":"{{{{{{expiresIn}}}}}}"}""");

		public void InboxAnswers(string rows) => Routes[":runQuery"] = _ => Json(rows);

		public void TakesOver()
		{
			Enrols();
			Routes["/takeOverDevice"] = Routes["/enrol"];
		}

		public void Enrols()
		{
			Routes["/enrol"] = _ => Json($$$$$$"""{"result":{"deviceId":"{{{{{{DeviceId}}}}}}","memberId":{{{{{{MemberId}}}}}},"token":"device-custom"}}""");
			Routes["signInWithCustomToken"] = _ => Json($$$$$$"""{"idToken":"{{{{{{IdToken}}}}}}","refreshToken":"{{{{{{RefreshToken}}}}}}","expiresIn":"3600"}""");
		}

		public void Resolves(long id, params (string DeviceId, DeviceKeys Keys)[] devices)
		{
			var listed = devices.Select(d => new
			{
				deviceId = d.DeviceId,
				memberId = 8,
				kemPublicKey = d.Keys.KemPublicKey,
			});

			var answer = JsonSerializer.Serialize(new { result = new { id, devices = listed, members = devices.Length + 1, reachable = devices.Length } });

			Routes["/resolveAudience"] = _ => Json(answer);
		}

		public void Sends(long id) =>
			Routes["/sendMessage"] = _ => Json($$$$$$"""{"result":{"id":{{{{{{id}}}}}},"createdAt":1835000000,"members":3,"reachable":2}}""");

		protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
		{
			var body = request.Content is null
				? string.Empty
				: await request.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);

			var recorded = new FakeRequest(
				request.Method.Method,
				request.RequestUri!.ToString(),
				request.Headers.Authorization?.ToString() ?? string.Empty,
				body)
			{
				Headers = request.Headers.ToDictionary(h => h.Key, h => string.Join(',', h.Value), StringComparer.OrdinalIgnoreCase),
			};

			lock (_gate)
			{
				Requests.Add(recorded);
			}

			if (Throws is not null && recorded.Url.Contains(ThrowsFor, StringComparison.Ordinal))
			{
				throw Throws;
			}

			foreach (var (part, answer) in Routes)
			{
				if (recorded.Url.Contains(part, StringComparison.Ordinal))
				{
					var reply = answer(recorded);

					return new HttpResponseMessage(reply.Status)
					{
						Content = new StringContent(reply.Body, Encoding.UTF8, "application/json"),
					};
				}
			}

			return new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent("{}") };
		}
	}

	/// <summary>What stays in WordPress.</summary>
	private sealed class SiteStub : ISiteClient
	{
		public FellowshipDirectory Directory { get; set; } = FellowshipDirectory.Empty;

		public string DirectoryAskedWith { get; private set; } = string.Empty;

		public Task<FellowshipDirectory> FetchDirectoryAsync(string idToken, CancellationToken cancellationToken = default)
		{
			DirectoryAskedWith = idToken;

			return Task.FromResult(Directory);
		}

		public Task<bool> RequestPasswordLinkAsync(string email, CancellationToken cancellationToken = default) => Task.FromResult(true);

		public Task<PasswordSetResult> SetPasswordAsync(string code, string password, CancellationToken cancellationToken = default) =>
			Task.FromResult(PasswordSetResult.Ok());

		/// <summary>What the site answers a member attestation with. Vouches by default.</summary>
		public Attestation MemberAnswer { get; set; } = Attestation.Ok(MemberAttestation);

		/// <summary>What the site answers an audience attestation with; null numbers each one it vouches for.</summary>
		public Attestation? AudienceAnswer { get; set; }

		/// <summary>The identity token each member attestation was asked with.</summary>
		public List<string> MemberAskedWith { get; } = [];

		/// <summary>The device token and audience each audience attestation was asked with.</summary>
		public List<(string Token, SendRequest Audience)> AudienceAskedWith { get; } = [];

		public Task<Attestation> AttestMemberAsync(string identityToken, CancellationToken cancellationToken = default)
		{
			MemberAskedWith.Add(identityToken);

			return Task.FromResult(MemberAnswer);
		}

		public Task<Attestation> AttestAudienceAsync(string deviceToken, SendRequest audience, CancellationToken cancellationToken = default)
		{
			AudienceAskedWith.Add((deviceToken, audience));

			return Task.FromResult(AudienceAnswer ?? Attestation.Ok($"{AudienceAttestation}-{AudienceAskedWith.Count}"));
		}
	}
}
