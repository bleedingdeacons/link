using System.Buffers.Text;
using System.Net;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using TheBleedingDeacons.Intergroup.Link.Models;
using TheBleedingDeacons.Intergroup.Link.Services;
using TheBleedingDeacons.Intergroup.Link.Services.Interfaces;
using TheBleedingDeacons.Principle;
using TheBleedingDeacons.Principle.Keys;
using Xunit;

namespace TheBleedingDeacons.Intergroup.Link.Tests;

/// <summary>
/// What Link sends the site, the Functions and Firestore, and reads back, from
/// the file both repositories keep: <c>Fixtures/link-api.json</c>, which is
/// <c>firebase/fixtures/link-api.json</c> in Fellowship.
///
/// <para>Fellowship's tests hold the site, the Functions and the access rules to the
/// same file, so a name changed on one side only turns one of the two red.</para>
/// </summary>
public sealed partial class FellowshipContractTests
{
	private const string Refresh = "refresh-token";
	private const string Device = "d_dave";
	private const string TheirDevice = "d_sue";
	private const long SignedInAt = 1_835_000_000;
	private const long MessageId = 1_879_040_000_000_000;

	/// <summary>When the file says Firestore stored things.</summary>
	private static readonly DateTimeOffset StoredAt = new(2028, 2, 24, 10, 13, 20, 500, TimeSpan.Zero);

	private static readonly string Text = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "link-api.json"));

	private static readonly JsonNode Shared = JsonNode.Parse(Text)!;

	private static readonly DeviceKeys Keys = Sealing.NewKeys();
	private static readonly DeviceKeys BackupKeys = Sealing.NewKeys();
	private static readonly DeviceKeys TheirKeys = Sealing.NewKeys();

	private static readonly string SignIn = Token(new { sub = "dave-signing-in", auth_time = SignedInAt });
	private static readonly string DeviceToken = Token(new { sub = Device, memberId = 7, kind = "device" });

	/// <summary>A message to this phone, sealed as the site seals one.</summary>
	private static readonly Envelope Incoming = EnvelopeSealer.Seal(
		Shared["messages"]!["from the site"]!.ToJsonString(),
		XWingPublicKey.TryParse(Keys.KemPublicKey, out var key) ? key : throw new InvalidOperationException("Not a key."),
		EnvelopePurpose.LinkMessage);

	private static readonly FellowshipConfiguration Site = new() { BaseUrl = "https://aa-bristol.org/amber" };
	private static readonly FirebaseConfiguration Firebase = new() { ApiKey = "api-key" };

	/// <summary>What the names in braces stand for here.</summary>
	private static readonly Dictionary<string, string> Named = new(StringComparer.Ordinal)
	{
		["sign_in"] = SignIn,
		["device_token"] = DeviceToken,
		["statement"] = "the-sites-statement",
		["password_token"] = "password-token",
		["custom_token"] = "custom-token",
		["code"] = "emailed-code",
		["project"] = Firebase.ProjectId,
		["device"] = Device,
		["other_device"] = "d_tablet",
		["event"] = "event-1",
		["their_device"] = TheirDevice,
		["kem_public_key"] = Keys.KemPublicKey,
		["signing_public_key"] = Keys.SigningPublicKey!,
		["their_kem_public_key"] = TheirKeys.KemPublicKey,
		["c"] = Incoming.C,
		["p"] = Incoming.P,
	};

	private static readonly EnrolmentRequest Enrolling = new() { FirebaseToken = SignIn, Keys = Keys, Platform = "android" };

	private static readonly EnrolmentRequest TakingOver = Enrolling with
	{
		Platform = "ios",
		TakeOverDeviceId = Device,
		TakeOverKeys = BackupKeys,
	};

	private static readonly SendRequest Sending = new()
	{
		Subject = "Intergroup moved",
		Body = "Now the 14th, same room — bring a friend.",
		MemberIds = [8, 10],
		ReplyToId = 1_879_039_000_000_000,
	};

	/// <summary>Each exchange with the site: the call that makes it, and what Link must take from the answer.</summary>
	private static readonly Dictionary<string, Func<SiteClient, CancellationToken, Task>> WithTheSite = new(StringComparer.Ordinal)
	{
		["confirm a member"] = async (site, stop) => Vouched(await site.AttestMemberAsync(SignIn, stop)),
		["confirm somebody who is not a member"] = async (site, stop) =>
			Refused("That address does not match a member record.", await site.AttestMemberAsync(SignIn, stop)),
		["confirm a sign-in that is too old"] = async (site, stop) =>
			Refused("That sign-in could not be verified.", await site.AttestMemberAsync(SignIn, stop)),
		["confirm who a message is for"] = async (site, stop) => Vouched(await site.AttestAudienceAsync(DeviceToken, Sending, stop)),
		["confirm a committee and the GSRs"] = async (site, stop) => Vouched(await site.AttestAudienceAsync(
			DeviceToken,
			Sending with { MemberIds = [], Committees = ["literature"], AllGsrs = true },
			stop)),
		["confirm a committee where that is switched off"] = async (site, stop) => Refused(
			"Sending to a committee or to all GSRs from the app is not enabled on this site.",
			await site.AttestAudienceAsync(DeviceToken, Sending with { MemberIds = [], Committees = ["literature"] }, stop)),
		["confirm nobody left to send to"] = async (site, stop) => Refused(
			"That message would not reach anybody.",
			await site.AttestAudienceAsync(DeviceToken, Sending with { MemberIds = [9999] }, stop)),
		["confirm from a phone that was removed"] = async (site, stop) => Refused(
			"This device is not signed in.",
			await site.AttestAudienceAsync(DeviceToken, Sending with { MemberIds = [8] }, stop)),

		["address book"] = async (site, stop) =>
		{
			var directory = await site.FetchDirectoryAsync(DeviceToken, stop);
			Assert.Equal(EveryMember, directory.Members);
			Assert.Equal([new DirectoryCommittee { Slug = "literature", Name = "Literature", ParentId = 1 }], directory.Committees);
			Assert.Equal(1, directory.GsrCount);
		},
		["address book where committees are switched off"] = async (site, stop) =>
		{
			var directory = await site.FetchDirectoryAsync(DeviceToken, stop);
			Assert.Equal(EveryMember, directory.Members);
			Assert.Empty(directory.Committees);
			Assert.Equal(0, directory.GsrCount);
		},
		["address book for a phone that was removed"] = async (site, stop) =>
			Assert.Empty((await site.FetchDirectoryAsync(DeviceToken, stop)).Members),

		["ask for a password link"] = async (site, stop) =>
			Assert.True(await site.RequestPasswordLinkAsync("dave@example.org", stop)),
		["set a password"] = async (site, stop) =>
			Assert.True((await site.SetPasswordAsync("emailed-code", "correct horse battery staple", stop)).Succeeded),
		["set a password that is too short"] = async (site, stop) => Assert.Equal(
			PasswordSetResult.Failed("Please use at least 14 characters. A few random words make a strong, memorable password."),
			await site.SetPasswordAsync("emailed-code", "short", stop)),
		["set a password with a used link"] = async (site, stop) => Assert.Equal(
			PasswordSetResult.Failed("That link has expired or has already been used. Please ask for a new one."),
			await site.SetPasswordAsync("emailed-code", "correct horse battery staple", stop)),
	};

	/// <summary>
	/// The same for the Functions, for Firestore, and for the one route of the site's
	/// that signs in to Firebase. Whatever else a call needs on the way is answered as
	/// the file says it is when all is well.
	/// </summary>
	private static readonly Dictionary<string, Func<FirebaseFellowshipClient, CancellationToken, Task>> WithFirebase = new(StringComparer.Ordinal)
	{
		["sign in with a password"] = async (client, stop) => Enrolled(await client.EnrolAsync(
			Enrolling with { FirebaseToken = string.Empty, Email = "dave@example.org", Password = "correct horse battery staple" },
			stop)),
		["sign in with the wrong password"] = async (client, stop) => Failed(
			"Email or password is incorrect.",
			await client.EnrolAsync(Enrolling with { FirebaseToken = string.Empty, Email = "dave@example.org", Password = "wrong" }, stop)),

		["enrol"] = async (client, stop) =>
			Enrolled(await client.EnrolAsync(Enrolling with { Label = "Dave's phone", PushToken = "push-dave" }, stop)),
		["enrol one phone too many"] = async (client, stop) => Failed(
			"This member already has 5 devices enrolled. Remove one before adding another.",
			await client.EnrolAsync(Enrolling, stop)),
		["enrol with a sign-in already used"] = async (client, stop) =>
			Failed("That sign-in could not be verified.", await client.EnrolAsync(Enrolling, stop)),

		["take over"] = async (client, stop) => Enrolled(
			await client.EnrolAsync(TakingOver with { Label = "Dave's new phone", PushToken = "push-new" }, stop),
			tookOver: true),

		// None of these is this phone's to take, so it enrols as a new one.
		["take over with an older key"] = async (client, stop) => Enrolled(await client.EnrolAsync(TakingOver, stop)),
		["take over a phone that was removed"] = async (client, stop) => Enrolled(await client.EnrolAsync(TakingOver, stop)),
		["take over a phone nobody knows"] = async (client, stop) => Enrolled(await client.EnrolAsync(TakingOver, stop)),

		["replace the key"] = async (client, stop) => Assert.Equal(
			RotateKeyResult.Ok(),
			await client.RotateKeyAsync(Refresh, new RotateKeyRequest { FirebaseToken = SignIn }, Keys, stop)),
		["sign out"] = async (client, stop) => Assert.True(await client.SignOutAsync(Refresh, stop)),

		["who a message reaches"] = async (client, stop) => Sent(await client.SendAsync(Refresh, Sending, stop)),
		["who a message reaches, from a phone that was removed"] = async (client, stop) =>
			Assert.Equal(SendResult.Failed("This device is not signed in."), await client.SendAsync(Refresh, Sending, stop)),
		["send"] = async (client, stop) => Sent(await client.SendAsync(Refresh, Sending, stop)),
		["send when who it reaches has changed"] = async (client, stop) =>
			Assert.Equal(SendResult.Failed("Who this message reaches has changed."), await client.SendAsync(Refresh, Sending, stop)),
		["send too often"] = async (client, stop) => Assert.Equal(
			SendResult.Failed("Too many messages sent from this device. Please wait a few minutes."),
			await client.SendAsync(Refresh, Sending, stop)),

		["collect messages"] = async (client, stop) =>
			Collected(Assert.Single((await client.FetchInboxAsync(Refresh, MessageId - 1024, stop)).Messages)),
		["collect messages when there are none"] = async (client, stop) =>
		{
			var page = await client.FetchInboxAsync(Refresh, MessageId - 1024, stop);
			Assert.Equal(FellowshipFailure.None, page.Failure);
			Assert.Empty(page.Messages);
			Assert.False(page.More);
		},
		["collect one message"] = async (client, stop) => Collected((await client.FetchMessageAsync(Refresh, MessageId, stop)).Message),
		["collect one message that is gone"] = async (client, stop) =>
			Assert.Equal(new InboxMessage { Gone = true }, await client.FetchMessageAsync(Refresh, MessageId + 1, stop)),
		["say a message arrived"] = async (client, stop) => Assert.True(await client.MarkReceivedAsync(Refresh, [MessageId], stop)),
		["say a message was read"] = async (client, stop) => Assert.True(await client.MarkReadAsync(Refresh, MessageId, stop)),
		["how far a sent message got"] = async (client, stop) => Assert.Equal(
			[new MessageReceipt(MessageId, Recipients: 1, Received: 1, Read: 0)],
			await client.FetchReceiptsAsync(Refresh, [MessageId], stop)),
		["changes to my phones"] = async (client, stop) =>
		{
			var enrolled = new DeviceChange
			{
				Id = "event-1",
				DeviceId = "d_tablet",
				Kind = "enrol",
				Actor = "member",
				SignInProvider = "google.com",
				Platform = "android",
				At = StoredAt,
			};
			Assert.Equal(
				[enrolled with { Kind = "takeOver", Platform = "ios", KeyProved = true }, enrolled, enrolled with { DeviceId = Device }],
				await client.FetchDeviceChangesAsync(Refresh, stop));
		},
		["who has joined"] = async (client, stop) =>
			Assert.Equal([new NewFellow(8, StoredAt), new NewFellow(7, StoredAt)], await client.FetchNewFellowsAsync(Refresh, stop)),
		["a new push address"] = async (client, stop) => Assert.True(await client.UpdatePushTokenAsync(Refresh, "push-later", stop)),
		["this phone's key has gone"] = async (client, stop) => Assert.True(await client.ReportKeyFaultAsync(Refresh, stop)),
	};

	/// <summary>Each push, and what Link must take from it.</summary>
	private static readonly Dictionary<string, Action<Dictionary<string, string>>> Pushes = new(StringComparer.Ordinal)
	{
		["a message"] = push => Collected(SealedMessage.FromPush(push), from: 7),
		["a message too long to carry"] = push =>
			Assert.Equal(new SealedMessage { Id = MessageId, Envelope = null, SenderMemberId = 7 }, SealedMessage.FromPush(push)),
		["a phone was added"] = push => Assert.Equal(new DeviceNotice("event-1", "enrol"), DeviceNotice.FromPush(push)),
		["somebody joined"] = push => Assert.Equal(new JoinNotice(8), JoinNotice.FromPush(push)),
	};

	private static readonly DirectoryMember[] EveryMember =
	[
		new() { Id = 7, Name = "Dave P", HomeGroup = "Tuesday Bristol", Position = "Literature Secretary", HasDevice = true },
		new() { Id = 10, Name = "Pat R", IsGsr = true, HasDevice = false },
		new() { Id = 8, Name = "Sue M", HomeGroup = "Tuesday Bristol", HasDevice = true },
	];

	public static TheoryData<string> ExchangeNames => [.. Exchanges.Keys];

	public static TheoryData<string> PushNames => [.. Shared["pushes"]!.AsObject().Select(push => push.Key)];

	[Theory]
	[MemberData(nameof(ExchangeNames))]
	public async Task LinkAsksAndReadsAsTheSharedFileSays(string name)
	{
		var exchange = Exchanges[name];
		var servers = new Servers(exchange);
		var site = new SiteClient(new HttpClient(servers), Site);
		var stop = TestContext.Current.CancellationToken;

		await (WithTheSite.TryGetValue(name, out var ask)
			? ask(site, stop)
			: WithFirebase[name](new FirebaseFellowshipClient(new HttpClient(servers), Firebase, Site, site), stop));

		// A send that is told who it reaches has changed is made twice, the same both times.
		var asked = servers.Asked.Where(request => request.Url == exchange.Url).ToList();
		Assert.NotEmpty(asked);
		Assert.All(asked, request =>
		{
			Assert.Equal(exchange.Method, request.Method);
			Assert.Equal(exchange.Bearer, request.Bearer);
			Assert.Equal(exchange.Body, Settled(request.Body));
		});
	}

	[Theory]
	[MemberData(nameof(PushNames))]
	public void LinkReadsAPushAsTheSharedFileSays(string name) =>
		Pushes[name](JsonSerializer.Deserialize<Dictionary<string, string>>(Filled(Shared["pushes"]![name]!))!);

	[Fact]
	public void LinkKeepsToTheSizesTheFunctionsTake()
	{
		var limits = Shared["limits"]!;

		Assert.Equal((int)limits["kem_public_key_bytes"]!, Convert.FromBase64String(Keys.KemPublicKey).Length);
		Assert.Equal((int)limits["signing_public_key_bytes"]!, Convert.FromBase64String(Keys.SigningPublicKey!).Length);
		Assert.Equal((int)limits["signature_bytes"]!, Convert.FromBase64String(Keys.Sign("anything")!).Length);
		Assert.Equal(
			(int)limits["envelope_characters"]!,
			typeof(FirebaseFellowshipClient).GetField("MaxEnvelopeLength", BindingFlags.NonPublic | BindingFlags.Static)!.GetRawConstantValue());
	}

	private static void Vouched(Attestation answer) => Assert.Equal(Attestation.Ok("the-sites-statement"), answer);

	private static void Refused(string message, Attestation answer) => Assert.Equal(Attestation.Refused(message), answer);

	private static void Failed(string message, EnrolmentResult result) => Assert.Equal(EnrolmentResult.Failed(message), result);

	private static void Enrolled(EnrolmentResult result, bool tookOver = false)
	{
		Assert.True(result.Succeeded, result.Error);
		Assert.Equal(tookOver, result.TookOver);
		Assert.Equal((Refresh, Device, 7L), (result.Session!.Token, result.Session.FirebaseDeviceId, result.Session.MemberId));
	}

	private static void Sent(SendResult result) => Assert.Equal(
		new SendResult { MessageId = MessageId, Recipients = 1, Addressed = 2, CreatedAt = SignedInAt },
		result);

	/// <summary>A message that arrived is the one the site sealed, and opens.</summary>
	private static void Collected(SealedMessage? message, long from = 8)
	{
		Assert.NotNull(message);
		Assert.Equal((MessageId, from), (message.Id, message.SenderMemberId));
		Assert.Equal(
			new LinkMessage
			{
				Id = MessageId,
				Uuid = "{uuid}",
				Subject = Sending.Subject,
				Body = Sending.Body,
				Sender = "Dave P",
				SenderId = 7,
				CreatedAt = SignedInAt,
				ReplyToId = Sending.ReplyToId,
			},
			MessageEnvelope.Open(message.Envelope, Keys));
	}

	/// <summary>
	/// A request's body, with what Link made afresh checked and then put back to the
	/// file's words for it.
	/// </summary>
	private static string Settled(string body)
	{
		if (body.Length == 0)
		{
			return body;
		}

		var json = JsonNode.Parse(body)!;
		if (json["data"]?["keySignature"] is { } signature)
		{
			Assert.True(MlDsa65.Verify(
				Encoding.UTF8.GetBytes($"takeover:{Device}:dave-signing-in:{SignedInAt}"),
				Convert.FromBase64String((string)signature!),
				Convert.FromBase64String(BackupKeys.SigningPublicKey!)));
			json["data"]!["keySignature"] = "{signature}";
		}

		foreach (var envelope in json["data"]?["envelopes"]?.AsArray() ?? [])
		{
			var opened = EnvelopeOpener.Open(
				new Envelope((int)envelope!["v"]!, (string)envelope["c"]!, (string)envelope["p"]!),
				TheirKeys,
				EnvelopePurpose.LinkMessage);
			Assert.NotNull(opened);

			var message = JsonNode.Parse(opened)!;
			Assert.True(Guid.TryParse((string?)message["uuid"], out _));
			message["uuid"] = "{uuid}";
			Assert.Equal(Canonical(Shared["messages"]!["from a phone"]!), Canonical(message));

			envelope["c"] = Incoming.C;
			envelope["p"] = Incoming.P;
		}

		return ReceiptTime().Replace(Canonical(json), "2028-02-24T10:13:20Z");
	}

	/// <summary>Every exchange in the file, by name.</summary>
	private static readonly Dictionary<string, Exchange> Exchanges = ReadExchanges();

	private static Dictionary<string, Exchange> ReadExchanges()
	{
		var exchanges = new Dictionary<string, Exchange>(StringComparer.Ordinal);
		var root = "https://aa-bristol.org/amber" + (string)Shared["site"]!["root"]!;
		var functions = $"https://{(string)Shared["functions"]!["region"]!}-{Firebase.ProjectId}.cloudfunctions.net/";

		foreach (var (name, it) in Shared["site"]!["exchanges"]!.AsObject())
		{
			exchanges.Add(name, Read(it!, root + (string)it!["path"]!, it["bearer"], it["body"]));
		}

		foreach (var (name, it) in Shared["functions"]!["calls"]!.AsObject())
		{
			exchanges.Add(name, Read(it!, functions + (string)it!["function"]!, it["bearer"], new JsonObject { ["data"] = it["data"]!.DeepClone() }));
		}

		foreach (var (name, it) in Shared["firestore"]!.AsObject())
		{
			var path = (string)it!["path"]!;
			exchanges.Add(name, Read(it, Firebase.Documents + (path[0] == ':' ? path : "/" + path), "{device_token}", it["body"]));
		}

		return exchanges;
	}

	private static Exchange Read(JsonNode it, string url, JsonNode? bearer, JsonNode? body) => new(
		(string?)it["method"] ?? "POST",
		new Uri(Filled(url)).AbsoluteUri,
		bearer is null ? null : "Bearer " + Filled((string)bearer!),
		body is null ? string.Empty : Canonical(JsonNode.Parse(Filled(body))!),
		(HttpStatusCode)(int)it["status"]!,
		it["answer"] is { } answer ? Filled(answer) : "{}");

	private static string Filled(JsonNode json) => Filled(json.ToJsonString());

	/// <summary>The text with each name in braces filled in, and any this side makes afresh left as it is.</summary>
	private static string Filled(string text) =>
		Name().Replace(text, name => Named.GetValueOrDefault(name.Groups[1].Value, name.Value));

	/// <summary>The same JSON always as the same text, whatever order its fields came in.</summary>
	private static string Canonical(JsonNode json) => json switch
	{
		JsonObject fields => "{" + string.Join(',', fields
			.OrderBy(field => field.Key, StringComparer.Ordinal)
			.Select(field => JsonSerializer.Serialize(field.Key) + ":" + (field.Value is null ? "null" : Canonical(field.Value)))) + "}",
		JsonArray items => "[" + string.Join(',', items.Select(item => item is null ? "null" : Canonical(item))) + "]",
		_ => json.ToJsonString(),
	};

	private static string Token(object claims) =>
		"e30." + Base64Url.EncodeToString(JsonSerializer.SerializeToUtf8Bytes(claims)) + ".signature";

	[GeneratedRegex(@"\{([a-z_]+)\}")]
	private static partial Regex Name();

	[GeneratedRegex(@"(?<=""timestampValue"":"")\d{4}-\d\d-\d\dT\d\d:\d\d:\d\dZ(?="")")]
	private static partial Regex ReceiptTime();

	private sealed record Exchange(string Method, string Url, string? Bearer, string Body, HttpStatusCode Status, string Answer);

	private sealed record Request(string Method, string Url, string? Bearer, string Body);

	/// <summary>
	/// The site, the Functions, Firestore and Google's sign-in. The exchange being tested is
	/// answered as the file says, and the rest as the file says they are when all is well.
	/// </summary>
	private sealed class Servers(Exchange tested) : HttpMessageHandler
	{
		private static readonly string[] AllWell =
		[
			"confirm a member", "confirm who a message is for", "address book", "sign in with a password",
			"enrol", "take over", "who a message reaches", "send",
		];

		private readonly Lock _gate = new();

		public List<Request> Asked { get; } = [];

		protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
		{
			var body = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken);
			var url = request.RequestUri!.AbsoluteUri;
			lock (_gate)
			{
				Asked.Add(new Request(request.Method.Method, url, request.Headers.Authorization?.ToString(), body));
			}

			var (status, answer) = Answer(url, body);

			return new HttpResponseMessage(status) { Content = new StringContent(answer, Encoding.UTF8, "application/json") };
		}

		private (HttpStatusCode Status, string Answer) Answer(string url, string body)
		{
			if (url == tested.Url)
			{
				return (tested.Status, tested.Answer);
			}

			// Google's own, which neither repository decides.
			if (url.StartsWith("https://securetoken.googleapis.com/", StringComparison.Ordinal))
			{
				return (HttpStatusCode.OK, $$"""{"id_token":"{{DeviceToken}}","refresh_token":"{{Refresh}}","expires_in":"3600"}""");
			}

			if (url.StartsWith("https://identitytoolkit.googleapis.com/", StringComparison.Ordinal))
			{
				var signedIn = (string)JsonNode.Parse(body)!["token"]! switch
				{
					"custom-token" => DeviceToken,
					"password-token" => SignIn,
					var other => throw new InvalidOperationException($"Nobody gave Link the token {other}."),
				};

				return (HttpStatusCode.OK, $$"""{"idToken":"{{signedIn}}","refreshToken":"{{Refresh}}","expiresIn":"3600"}""");
			}

			var usual = AllWell.Select(name => Exchanges[name]).FirstOrDefault(exchange => exchange.Url == url)
				?? throw new InvalidOperationException($"Link asked for {url}, which the shared file does not have.");

			return (usual.Status, usual.Answer);
		}
	}
}
