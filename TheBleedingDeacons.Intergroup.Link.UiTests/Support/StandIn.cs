using System.Buffers.Text;
using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using TheBleedingDeacons.Intergroup.Link.Models;
using TheBleedingDeacons.Intergroup.Link.Support;
using TheBleedingDeacons.Principle;
using TheBleedingDeacons.Principle.Keys;

namespace TheBleedingDeacons.Intergroup.Link.UiTests.Support;

/// <summary>A member of the intergroup, as the directory lists them.</summary>
public sealed record Fellow(long Id, string Name, bool HasLink = true);

/// <summary>A message the phone sent, opened with the key of somebody it was sealed to.</summary>
public sealed record Posted(LinkMessage Message, IReadOnlyList<long> To);

/// <summary>
/// The intergroup's site, Firebase sign-in, Firestore and Fellowship's
/// Functions, as far as Link uses them, on one port of this PC. A UI-test
/// build sends everything here, with the host it was meant for as the first
/// part of the path.
///
/// <para>Messages are sealed and opened for real, with the phone's own public
/// key and with keys made here for everybody else, so a flow that reads a
/// message has shown the encryption works on that phone.</para>
/// </summary>
public sealed class StandIn : IDisposable
{
	/// <summary>The member who signs in.</summary>
	public static readonly Fellow Me = new(7, "Pat N");

	public static readonly Fellow Dave = new(8, "Dave B");

	public static readonly Fellow Jo = new(9, "Jo B");

	/// <summary>Has no phone with Link on it.</summary>
	public static readonly Fellow Sam = new(10, "Sam T", HasLink: false);

	public const string Email = "pat@example.org";

	public const string ResetCode = "reset-code";

	private const string WrongPassword = "That email address and password do not match.";

	private readonly Lock _gate = new();
	private readonly HttpListener _listener = new();
	private readonly Task _serving;
	private readonly Dictionary<long, DeviceKeys> _keys = new() { [Dave.Id] = DeviceKeys.Generate(signing: true), [Jo.Id] = DeviceKeys.Generate(signing: true) };
	private readonly SortedDictionary<long, JsonObject> _inbox = [];
	private readonly List<JsonObject> _phones = [];
	private readonly List<Posted> _posted = [];
	private readonly List<string> _receipts = [];
	private readonly List<string> _codesAskedFor = [];
	private readonly List<string> _unknown = [];
	private readonly List<JsonObject> _deviceEvents = [];
	private readonly List<JsonObject> _joined = [];
	private readonly Dictionary<long, (int Received, int Read)> _seen = [];
	private string _kemPublicKey = string.Empty;
	private long _lastId;

	public StandIn(int port = UiTestSettings.Port)
	{
		_listener.Prefixes.Add($"http://127.0.0.1:{port}/");
		_listener.Start();
		_serving = Task.Run(ServeAsync);
	}

	public string Password { get; private set; } = "first-password";

	/// <summary>Take each request and hang up without answering, as when a signal goes partway through.</summary>
	public bool HangsUp { get; set; }

	/// <summary>The phone has been signed out by the intergroup.</summary>
	public bool Revoked { get; set; }

	/// <summary>What went wrong here rather than in the app, for the test to report.</summary>
	public Exception? Failure { get; private set; }

	/// <summary>What each enrolment sent: its keys, platform and label.</summary>
	public IReadOnlyList<JsonObject> Phones => Read(_phones);

	public IReadOnlyList<Posted> Sent => Read(_posted);

	/// <summary>Such as "readAt 1234", in the order they came.</summary>
	public IReadOnlyList<string> Receipts => Read(_receipts);

	public IReadOnlyList<string> CodesAskedFor => Read(_codesAskedFor);

	/// <summary>Requests to addresses this does not know.</summary>
	public IReadOnlyList<string> Unknown => Read(_unknown);

	/// <summary>How many times the phone has been taken off the list.</summary>
	public int SignOuts { get; private set; }

	public void Dispose()
	{
		_listener.Stop();
		_serving.Wait(TimeSpan.FromSeconds(5));
		_listener.Close();
	}

	// ── What a test arranges ──────────────────────────────────────────

	/// <summary>Seal a message to the phone and leave it in its inbox. Answers its id.</summary>
	public long Deliver(Fellow from, string subject, string body, long replyTo = 0)
	{
		lock (_gate)
		{
			if (_kemPublicKey.Length == 0)
			{
				throw new InvalidOperationException("No phone has signed in, so there is no key to seal to.");
			}

			return Put(from, subject, body, replyTo, _kemPublicKey);
		}
	}

	/// <summary>Leave a message sealed to some other key, as after a phone has lost its own.</summary>
	public void DeliverUnopenable(Fellow from, string subject)
	{
		lock (_gate)
		{
			Put(from, subject, "Nobody can read this.", 0, DeviceKeys.Generate(signing: false).KemPublicKey);
		}
	}

	/// <summary>Everybody a message went to has received it, or read it.</summary>
	public void MarkSeen(long id, bool read)
	{
		lock (_gate)
		{
			var everyone = _posted.Single(p => p.Message.Id == id).To.Count;
			_seen[id] = (everyone, read ? everyone : 0);
		}
	}

	/// <summary>Another phone was added to the member's account, just now.</summary>
	public void AddAnotherPhone()
	{
		lock (_gate)
		{
			_deviceEvents.Insert(0, DeviceEvent("another-phone", "enrol", DateTimeOffset.UtcNow));
		}
	}

	/// <summary>Somebody joined Link, just now.</summary>
	public void Join(Fellow fellow)
	{
		lock (_gate)
		{
			_joined.Insert(0, new JsonObject { ["memberId"] = Whole(fellow.Id), ["joinedAt"] = At(DateTimeOffset.UtcNow) });
		}
	}

	private long Put(Fellow from, string subject, string body, long replyTo, string publicKey)
	{
		if (!XWingPublicKey.TryParse(publicKey, out var key))
		{
			throw new InvalidOperationException("The phone's public key is not an X-Wing key.");
		}

		var id = NextId();
		var envelope = MessageEnvelope.Seal(
			new Dictionary<string, object>(StringComparer.Ordinal)
			{
				["id"] = id,
				["uuid"] = Guid.NewGuid().ToString(),
				["subject"] = subject,
				["body"] = body,
				["sender"] = from.Name,
				["sender_id"] = from.Id,
				["created_at"] = id / 1024 / 1000,
				["reply_to"] = replyTo,
				["read_at"] = 0,
			},
			key);
		_inbox[id] = new JsonObject
		{
			["seq"] = Whole(id),
			["v"] = Whole(envelope.V),
			["c"] = Words(envelope.C),
			["p"] = Words(envelope.P),
			["senderMemberId"] = Whole(from.Id),
		};
		return id;
	}

	private long NextId() => _lastId = Math.Max(_lastId + 1, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() * 1024);

	private List<T> Read<T>(List<T> from)
	{
		lock (_gate)
		{
			return [.. from];
		}
	}

	// ── Serving ───────────────────────────────────────────────────────

	private async Task ServeAsync()
	{
		while (_listener.IsListening)
		{
			HttpListenerContext context;
			try
			{
				context = await _listener.GetContextAsync();
			}
			catch (Exception e) when (e is HttpListenerException or ObjectDisposedException)
			{
				return; // Stopped.
			}

			try
			{
				if (HangsUp)
				{
					context.Response.Abort();
					continue;
				}

				using var reader = new StreamReader(context.Request.InputStream, Encoding.UTF8);
				var body = await reader.ReadToEndAsync();
				HttpStatusCode status;
				JsonNode json;
				lock (_gate)
				{
					(status, json) = Answer(context.Request, body);
				}

				var bytes = Encoding.UTF8.GetBytes(json.ToJsonString());
				// A connection left open would still work after LoseSignal.
				context.Response.KeepAlive = false;
				context.Response.StatusCode = (int)status;
				context.Response.ContentType = "application/json";
				context.Response.ContentLength64 = bytes.Length;
				await context.Response.OutputStream.WriteAsync(bytes);
				context.Response.Close();
			}
			catch (Exception e) when (e is HttpListenerException or IOException)
			{
				// The app was stopped while it waited, which a test does on purpose.
			}
			catch (Exception e)
			{
				Failure ??= e;
				context.Response.Abort();
			}
		}
	}

	private (HttpStatusCode Status, JsonNode Json) Answer(HttpListenerRequest request, string body)
	{
		var path = request.Url!.AbsolutePath.TrimStart('/');
		var slash = path.IndexOf('/', StringComparison.Ordinal);
		var (host, route) = slash < 0 ? (path, string.Empty) : (path[..slash], path[(slash + 1)..]);
		var json = body.StartsWith('{') ? JsonNode.Parse(body)!.AsObject() : [];

		const string site = "wp-json/fellowship/v1/";
		if (host == new Uri(UiTestSettings.BaseUrl).Host && route.StartsWith(site, StringComparison.Ordinal))
		{
			return Site(route[site.Length..], json, Bearer(request));
		}

		if (host.EndsWith(".cloudfunctions.net", StringComparison.Ordinal))
		{
			return Function(route, json["data"]!.AsObject(), Bearer(request));
		}

		return host switch
		{
			"identitytoolkit.googleapis.com" => SignIn(Text(json["token"])),
			"securetoken.googleapis.com" when Revoked => Refuse(HttpStatusCode.BadRequest, "USER_DISABLED"),
			"securetoken.googleapis.com" => Ok(new JsonObject { ["id_token"] = Token("phone"), ["expires_in"] = "3600" }),
			"firestore.googleapis.com" => Firestore(request, route, json),
			_ => NotKnown(request),
		};
	}

	/// <summary>The WordPress site: passwords, attestations and the directory.</summary>
	private (HttpStatusCode Status, JsonNode Json) Site(string route, JsonObject json, string bearer)
	{
		switch (route)
		{
			case "auth/identity/password":
				return Text(json["email"]) == Email && Text(json["password"]) == Password
					? Ok(new JsonObject { ["token"] = "member" })
					: (HttpStatusCode.Unauthorized, new JsonObject { ["message"] = WrongPassword });

			case "auth/password/request":
				_codesAskedFor.Add(Text(json["email"]));
				return Ok(new JsonObject());

			case "auth/password/complete":
				if (Text(json["token"]) != ResetCode)
				{
					return (HttpStatusCode.BadRequest, new JsonObject { ["message"] = "That code is not right, or it has expired." });
				}

				Password = Text(json["password"]);
				return Ok(new JsonObject());

			case "attest/member" when bearer == Token("member"):
			case "attest/audience" when bearer == Token("phone"):
				return Ok(new JsonObject { ["attestation"] = "attested" });

			case "directory" when bearer == Token("phone"):
				return Ok(new JsonObject
				{
					["members"] = new JsonArray([.. new[] { Me, Dave, Jo, Sam }.Select(f => new JsonObject
					{
						["id"] = f.Id,
						["name"] = f.Name,
						["hasDevice"] = f.HasLink,
					})]),
					["committees"] = new JsonArray(),
					["gsrs"] = 0,
				});

			default:
				return (HttpStatusCode.Forbidden, new JsonObject { ["message"] = $"The stand-in does not answer {route} for this caller." });
		}
	}

	/// <summary>Firebase sign-in: one token proves the member, the next is the phone's own.</summary>
	private static (HttpStatusCode Status, JsonNode Json) SignIn(string customToken) => Ok(new JsonObject
	{
		["idToken"] = Token(customToken),
		["refreshToken"] = "refresh-" + customToken,
		["expiresIn"] = "3600",
	});

	private (HttpStatusCode Status, JsonNode Json) Function(string name, JsonObject data, string bearer)
	{
		var whose = name is "enrol" or "replaceKey" ? "member" : "phone";
		if (bearer != Token(whose) || (name != "signOut" && Text(data["attestation"]) != "attested"))
		{
			return Refuse(HttpStatusCode.Unauthorized, "Please sign in again.");
		}

		switch (name)
		{
			case "enrol":
				_phones.Add(data.DeepClone().AsObject());
				_kemPublicKey = Text(data["kemPublicKey"]);
				_deviceEvents.Insert(0, DeviceEvent("phone", "enrol", DateTimeOffset.UtcNow));
				Revoked = false;
				return Result(new JsonObject { ["token"] = "phone", ["deviceId"] = "phone", ["memberId"] = Me.Id });

			case "replaceKey":
				// What was sealed to the old key would only raise the same fault again.
				_kemPublicKey = Text(data["kemPublicKey"]);
				_inbox.Clear();
				return Result([]);

			case "signOut":
				SignOuts++;
				_kemPublicKey = string.Empty;
				return Result([]);

			case "resolveAudience":
				return Result(new JsonObject
				{
					["id"] = NextId(),
					["devices"] = new JsonArray([.. Members(data).Where(_keys.ContainsKey).Select(id => new JsonObject
					{
						["deviceId"] = Invariant(id),
						["kemPublicKey"] = _keys[id].KemPublicKey,
					})]),
				});

			case "sendMessage":
				return Send(data);

			default:
				return Refuse(HttpStatusCode.NotFound, name);
		}
	}

	private (HttpStatusCode Status, JsonNode Json) Send(JsonObject data)
	{
		var id = data["id"]!.GetValue<long>();
		var to = new List<long>();
		LinkMessage? opened = null;
		foreach (var sealedTo in data["envelopes"]!.AsArray().Select(e => e!.AsObject()))
		{
			var member = long.Parse(Text(sealedTo["deviceId"]), CultureInfo.InvariantCulture);
			var envelope = new Envelope(sealedTo["v"]!.GetValue<int>(), Text(sealedTo["c"]), Text(sealedTo["p"]));
			opened = MessageEnvelope.Open(envelope, _keys[member])
				?? throw new InvalidOperationException($"Member {member} could not open what the phone sealed to them.");
			to.Add(member);
		}

		_posted.Add(new Posted(opened ?? throw new InvalidOperationException("The phone sent a message to nobody."), to));
		_seen[id] = (0, 0);
		return Result(new JsonObject { ["id"] = id, ["reachable"] = to.Count, ["members"] = Members(data).Count, ["createdAt"] = id / 1024 / 1000 });
	}

	private (HttpStatusCode Status, JsonNode Json) Firestore(HttpListenerRequest request, string route, JsonObject json)
	{
		if (Revoked || Bearer(request) != Token("phone"))
		{
			return Refuse(HttpStatusCode.Forbidden, "PERMISSION_DENIED");
		}

		var path = route[(route.IndexOf("/documents", StringComparison.Ordinal) + "/documents".Length)..];
		if (path.EndsWith(":runQuery", StringComparison.Ordinal))
		{
			var query = json["structuredQuery"]!.AsObject();
			return Text(query["from"]![0]!["collectionId"]) switch
			{
				"inbox" => Rows(_inbox
					.Where(m => m.Key > long.Parse(Text(query["where"]!["fieldFilter"]!["value"]!["integerValue"]), CultureInfo.InvariantCulture))
					.Select(m => (Invariant(m.Key), m.Value))),
				"messages" => Rows(_seen.Select(m => (Invariant(m.Key), new JsonObject
				{
					["recipientCount"] = Whole(_posted.Single(p => p.Message.Id == m.Key).To.Count),
					["receivedCount"] = Whole(m.Value.Received),
					["readCount"] = Whole(m.Value.Read),
				}))),
				"deviceEvents" => Rows(_deviceEvents.Select((e, i) => ("event-" + Invariant(i), e))),
				"fellows" => Rows(_joined.Select((e, i) => ("fellow-" + Invariant(i), e))),
				_ => NotKnown(request),
			};
		}

		if (request.HttpMethod != "PATCH")
		{
			return NotKnown(request);
		}

		// messages/{id}/receipts/{member}, or the phone's own record.
		var parts = path.Trim('/').Split('/');
		if (parts is ["messages", var id, "receipts", var member] && member == Invariant(Me.Id))
		{
			_receipts.Add($"{request.QueryString["updateMask.fieldPaths"]} {id}");
		}

		return Ok(new JsonObject());
	}

	private (HttpStatusCode Status, JsonNode Json) NotKnown(HttpListenerRequest request)
	{
		_unknown.Add($"{request.HttpMethod} {request.Url!.AbsolutePath}");
		return (HttpStatusCode.NotFound, new JsonObject());
	}

	// ── Google's ways of writing things ───────────────────────────────

	/// <summary>A token as Firebase writes one, unsigned: Link reads it and cannot check it.</summary>
	private static string Token(string whose)
	{
		var claims = new JsonObject { ["sub"] = whose, ["memberId"] = Me.Id, ["auth_time"] = 1_800_000_000 };
		return $"e30.{Base64Url.EncodeToString(Encoding.UTF8.GetBytes(claims.ToJsonString()))}.{whose}";
	}

	private static string Bearer(HttpListenerRequest request) =>
		(request.Headers["Authorization"] ?? string.Empty).Replace("Bearer ", string.Empty, StringComparison.Ordinal);

	private static List<long> Members(JsonObject data) =>
		data["memberIds"] is JsonArray ids ? [.. ids.Select(id => id!.GetValue<long>())] : [];

	private static JsonObject DeviceEvent(string device, string kind, DateTimeOffset at) => new()
	{
		["memberId"] = Whole(Me.Id),
		["deviceId"] = Words(device),
		["kind"] = Words(kind),
		["actor"] = Words("member"),
		["signInProvider"] = Words("custom"),
		["platform"] = Words("android"),
		["at"] = At(at),
		["keyProved"] = new JsonObject { ["booleanValue"] = true },
	};

	/// <summary>Firestore answers a query that found nothing with one row that holds no document.</summary>
	private static (HttpStatusCode Status, JsonNode Json) Rows(IEnumerable<(string Name, JsonObject Fields)> documents)
	{
		var rows = new JsonArray();
		foreach (var (name, fields) in documents)
		{
			rows.Add(new JsonObject { ["document"] = new JsonObject { ["name"] = "documents/" + name, ["fields"] = fields.DeepClone() } });
		}

		if (rows.Count == 0)
		{
			rows.Add(new JsonObject { ["readTime"] = Moment(DateTimeOffset.UtcNow) });
		}

		return Ok(rows);
	}

	private static (HttpStatusCode Status, JsonNode Json) Ok(JsonNode json) => (HttpStatusCode.OK, json);

	private static (HttpStatusCode Status, JsonNode Json) Result(JsonObject result) => Ok(new JsonObject { ["result"] = result });

	private static (HttpStatusCode Status, JsonNode Json) Refuse(HttpStatusCode status, string message) =>
		(status, new JsonObject { ["error"] = new JsonObject { ["message"] = message } });

	private static JsonObject Whole(long value) => new() { ["integerValue"] = Invariant(value) };

	private static JsonObject Words(string value) => new() { ["stringValue"] = value };

	private static JsonObject At(DateTimeOffset value) => new() { ["timestampValue"] = Moment(value) };

	private static string Moment(DateTimeOffset value) => value.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture);

	private static string Invariant(long value) => value.ToString(CultureInfo.InvariantCulture);

	private static string Text(JsonNode? node) => node?.GetValueKind() == JsonValueKind.String ? node.GetValue<string>() : string.Empty;
}
