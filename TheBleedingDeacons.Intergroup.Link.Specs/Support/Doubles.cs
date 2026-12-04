using TheBleedingDeacons.Intergroup.Link.Models;
using TheBleedingDeacons.Intergroup.Link.Services.Interfaces;

namespace TheBleedingDeacons.Intergroup.Link.Specs.Support;

/// <summary>
/// A scripted Fellowship.
///
/// <para>Deliberately a recording double rather than a mock with
/// expectations: a scenario says "the intergroup was told this handset
/// cannot read its messages", and that reads better as a question asked
/// of a list afterwards than as an expectation set up before.</para>
///
/// <para>Each route answers whatever the scenario set on it and records
/// what it was asked, so a feature can drive the handset through outcomes
/// a real server would need a revoked device or a tunnel to produce.</para>
/// </summary>
public sealed class FakeFellowshipClient : IFellowshipClient
{
	/// <summary>
	/// The messages Fellowship holds, in the clear, as it actually holds
	/// them.
	///
	/// <para><b>Plaintext, and sealed only when a handset asks.</b> That
	/// is what the server does — <c>MessageController::inbox</c> calls
	/// <c>seal(payloadFor($message), $device-&gt;publicKey)</c> on every
	/// fetch, from a body stored as plain TEXT. A double that handed back
	/// envelopes sealed once, when the scenario wrote them, would model a
	/// store-sealed server this repository does not talk to — and it did,
	/// which is how a feature file came to claim that replacing a key
	/// loses every message sent before it. It does not.</para>
	/// </summary>
	public List<ServerMessage> Stored { get; } = [];

	/// <summary>
	/// The public half Fellowship holds for this device, and therefore the
	/// one it seals to.
	///
	/// <para>Separate from whatever the handset is carrying, because the
	/// two genuinely do come apart: a keystore entry is invalidated and
	/// the server knows nothing about it until the handset presents a
	/// replacement. Rotation is the moment they are put back in step.
	/// </para>
	/// </summary>
	public string DevicePublicKey { get; set; } = string.Empty;

	/// <summary>
	/// How many messages one poll hands back: Fellowship's default page.
	///
	/// <para>A double that answered everything at once could never show a
	/// handset that is more than a page behind, which is where messages
	/// went missing.</para>
	/// </summary>
	public int PageSize { get; set; } = 50;

	/// <summary>How many of this member's messages are unread, per the server.</summary>
	public int Unread { get; set; }

	/// <summary>A refusal to answer with instead of a page, or null.</summary>
	public InboxPage? Refusal { get; set; }

	/// <summary>
	/// Message ids to corrupt on the way out, one byte of ciphertext each.
	/// GCM authenticates, so these are payloads that will not open rather
	/// than ones that open to nonsense.
	///
	/// <para>Per message rather than per page, because the scenario that
	/// matters is one bad envelope among good ones.</para>
	/// </summary>
	public HashSet<long> Tampered { get; } = [];

	public SignInStart? SignIn { get; set; } =
		new() { State = "state-1", Nonce = "nonce-1" };

	public EnrolmentResult Enrolment { get; set; } =
		EnrolmentResult.Ok(new DeviceSession { Token = "device-token", MemberId = 7, MemberName = "Dave B" });

	public PasswordSetResult PasswordSet { get; set; } = PasswordSetResult.Ok();

	public bool PasswordLinkAccepted { get; set; } = true;

	public SendResult Send { get; set; } = new() { MessageId = 900, Recipients = 1 };

	public FellowshipDirectory Directory { get; set; } = FellowshipDirectory.Empty;

	public bool MarkReadAccepted { get; set; } = true;

	/// <summary>
	/// Every message id this handset has acknowledged, whether or not the
	/// server accepted it.
	/// </summary>
	public List<long> Acknowledged { get; } = [];

	/// <summary>
	/// Whether an acknowledgement is accepted. False is a Fellowship too
	/// old to have the route.
	/// </summary>
	public bool AcknowledgementAccepted { get; set; } = true;

	/// <summary>
	/// Whether the receipts route exists. False answers every request the
	/// way an older Fellowship does — as a refusal.
	/// </summary>
	public bool ReceiptsAvailable { get; set; } = true;

	/// <summary>Every sent-message id asked about, once per time it was asked.</summary>
	public List<long> AskedForReceipts { get; } = [];

	/// <summary>
	/// What became of each message this member sent, per recipient by
	/// name, as the server's recipient rows record it.
	///
	/// <para>Per recipient rather than a count, because the counts are the
	/// server's arithmetic and that arithmetic is the thing being modelled:
	/// a read counts as received even when the acknowledgement never
	/// arrived, which a scenario can only show if the two are kept
	/// apart.</para>
	/// </summary>
	public Dictionary<long, Dictionary<string, RecipientRow>> Recipients { get; } = [];

	/// <summary>Every <c>sinceId</c> the handset has polled with, in order.</summary>
	public List<long> PolledSince { get; } = [];

	/// <summary>Every message id reported read to the server, in order.</summary>
	public List<long> MarkedRead { get; } = [];

	public List<EnrolmentRequest> Enrolments { get; } = [];

	public List<SendRequest> Sent { get; } = [];

	public List<string> RotatedKeys { get; } = [];

	public int KeyFaultReports { get; private set; }

	public int SignOuts { get; private set; }

	public Task<SignInStart?> StartSignInAsync(string provider, CancellationToken cancellationToken) =>
		Task.FromResult(SignIn);

	public Task<EnrolmentResult> EnrolAsync(EnrolmentRequest request, CancellationToken cancellationToken)
	{
		Enrolments.Add(request);

		return Task.FromResult(Enrolment);
	}

	public Task<bool> RequestPasswordLinkAsync(string email, CancellationToken cancellationToken) =>
		Task.FromResult(PasswordLinkAccepted);

	public Task<PasswordSetResult> SetPasswordAsync(string code, string password, CancellationToken cancellationToken) =>
		Task.FromResult(PasswordSet);

	/// <summary>
	/// Answers what is waiting above <paramref name="sinceId"/>, and not
	/// what is waiting at or below it.
	///
	/// <para><b>The filter is here because the server has one.</b>
	/// Fellowship's query is <c>message_id &gt; %d</c>, strictly
	/// exclusive. A double that handed back its whole page whatever it was
	/// asked would let a scenario prove things no real handset can do —
	/// most obviously that a message a poll has already collected comes
	/// back carrying a read flag set on another device, which it does
	/// not.</para>
	///
	/// <para><b>And it pages as the server does</b>: oldest first, a page
	/// at a time, saying whether there is more. Fellowship paged newest
	/// first until 2026-10-03, which is how a handset more than a page
	/// behind lost everything underneath the first page.</para>
	/// </summary>
	public Task<InboxPage> FetchInboxAsync(string token, long sinceId, CancellationToken cancellationToken)
	{
		PolledSince.Add(sinceId);

		if (Refusal is not null)
		{
			return Task.FromResult(Refusal);
		}

		var waiting = Stored
			.Where(message => message.Id > sinceId)
			.OrderBy(message => message.Id)
			.ToList();

		var page = waiting
			.Take(PageSize)
			.Select(message => Sealing.Seal(message.Id, message.Payload, DevicePublicKey))
			.Select(envelope => Tampered.Contains(envelope.Id) ? Sealing.Tamper(envelope) : envelope)
			.ToList();

		return Task.FromResult(new InboxPage { Messages = page, Unread = Unread, More = waiting.Count > PageSize });
	}

	public Task<bool> MarkReadAsync(string token, long messageId, CancellationToken cancellationToken)
	{
		MarkedRead.Add(messageId);

		return Task.FromResult(MarkReadAccepted);
	}

	public Task<bool> MarkReceivedAsync(string token, IReadOnlyCollection<long> messageIds, CancellationToken cancellationToken)
	{
		Acknowledged.AddRange(messageIds);

		return Task.FromResult(AcknowledgementAccepted);
	}

	/// <summary>The record of changes to this member's devices, in any order.</summary>
	public List<DeviceChange> DeviceChanges { get; } = [];

	/// <summary>False when the record can't be read: offline, or refused.</summary>
	public bool DeviceChangesAvailable { get; set; } = true;

	/// <summary>The record newest first, as Firebase answers it.</summary>
	public Task<IReadOnlyList<DeviceChange>?> FetchDeviceChangesAsync(string token, CancellationToken cancellationToken = default) =>
		Task.FromResult<IReadOnlyList<DeviceChange>?>(
			DeviceChangesAvailable ? DeviceChanges.OrderByDescending(change => change.At).ToList() : null);

	/// <summary>Who has joined Link, in any order. Only those to be welcomed, as Firebase's query asks.</summary>
	public List<NewFellow> NewFellows { get; } = [];

	/// <summary>False when the record of joins can't be read: offline, or refused.</summary>
	public bool NewFellowsAvailable { get; set; } = true;

	/// <summary>How many times the directory was asked for.</summary>
	public int DirectoryRequests { get; private set; }

	/// <summary>The newest joins first, as Firebase answers them.</summary>
	public Task<IReadOnlyList<NewFellow>?> FetchNewFellowsAsync(string token, CancellationToken cancellationToken = default) =>
		Task.FromResult<IReadOnlyList<NewFellow>?>(
			NewFellowsAvailable ? NewFellows.OrderByDescending(fellow => fellow.JoinedAt).ToList() : null);

	/// <summary>
	/// Counts for the ids asked about that this member sent. Anything else
	/// is left out, as Fellowship leaves it out.
	/// </summary>
	public Task<IReadOnlyList<MessageReceipt>?> FetchReceiptsAsync(
		string token, IReadOnlyCollection<long> messageIds, CancellationToken cancellationToken)
	{
		AskedForReceipts.AddRange(messageIds);

		if (!ReceiptsAvailable)
		{
			return Task.FromResult<IReadOnlyList<MessageReceipt>?>(null);
		}

		var receipts = messageIds
			.Where(Recipients.ContainsKey)
			.Select(id => new MessageReceipt(
				id,
				Recipients[id].Count,
				Recipients[id].Values.Count(row => row.Received || row.Read),
				Recipients[id].Values.Count(row => row.Read)))
			.ToList();

		return Task.FromResult<IReadOnlyList<MessageReceipt>?>(receipts);
	}

	public Task<SendResult> SendAsync(string token, SendRequest request, CancellationToken cancellationToken)
	{
		Sent.Add(request);

		return Task.FromResult(Send);
	}

	public Task<FellowshipDirectory> FetchDirectoryAsync(string token, CancellationToken cancellationToken)
	{
		DirectoryRequests++;

		return Task.FromResult(Directory);
	}

	public Task<bool> UpdatePushTokenAsync(string token, string pushToken, CancellationToken cancellationToken) =>
		Task.FromResult(true);

	public Task<RotateKeyResult> RotateKeyAsync(
		string token, RotateKeyRequest request, CancellationToken cancellationToken)
	{
		RotatedKeys.Add(request.PublicKey);

		// A credential is required since Fellowship 1.7, and the double
		// enforces it so a scenario cannot prove a rotation the server
		// would refuse.
		var proven = request.FirebaseToken.Length > 0
			|| request.IdToken.Length > 0
			|| (request.Email.Length > 0 && request.Password.Length > 0);

		return Task.FromResult(proven
			? RotateKeyResult.Ok()
			: RotateKeyResult.Failed("Sign in to replace this key."));
	}

	public Task<bool> ReportKeyFaultAsync(string token, CancellationToken cancellationToken)
	{
		KeyFaultReports++;

		return Task.FromResult(true);
	}

	public Task<string> SessionProofAsync(string token, CancellationToken cancellationToken) =>
		Task.FromResult("id-token");

	public Task<bool> SignOutAsync(string token, CancellationToken cancellationToken)
	{
		SignOuts++;

		return Task.FromResult(true);
	}
}

/// <summary>
/// This handset's keypair, held in a field instead of a keychain.
///
/// <para>The real one is <c>SecureStorage</c> and therefore MAUI, which
/// is the whole reason <see cref="IDeviceKeyStore"/> exists. The keys
/// themselves are real RSA-2048 — a scenario about a message that will
/// not open has to be able to seal one that genuinely will not.</para>
///
/// <para><b>Losing the key here loses it only here.</b> When a platform
/// invalidates a keystore entry the handset stops being able to read its
/// private half, and Fellowship goes on holding the public half it was
/// given and goes on sealing to it, knowing nothing. That asymmetry lives
/// in <see cref="FakeFellowshipClient.DevicePublicKey"/>, which is the
/// server's copy and is untouched by anything here — so a scenario can
/// lose a key and still have messages arrive that genuinely cannot be
/// opened.</para>
/// </summary>
public sealed class FakeDeviceKeyStore : IDeviceKeyStore
{
	private Sealing.Keypair? _keys = Sealing.NewKeypair();

	public int Regenerations { get; private set; }

	public Task<bool> HasKeyAsync() => Task.FromResult(_keys is not null);

	/// <summary>
	/// A new keypair, which is also how a scenario reproduces the fault
	/// this app is most careful about: everything sealed to the old half
	/// is now unopenable, here and on the server both.
	/// </summary>
	public Task<string> RegenerateAsync()
	{
		Regenerations++;
		_keys = Sealing.NewKeypair();

		return Task.FromResult(_keys.PublicKey);
	}

	public Task<string> ImportAsync(string privateKeyPem)
	{
		using var rsa = System.Security.Cryptography.RSA.Create();
		rsa.ImportFromPem(privateKeyPem);

		_keys = new Sealing.Keypair
		{
			PublicKey = Convert.ToBase64String(rsa.ExportSubjectPublicKeyInfo()),
			PrivateKeyPem = privateKeyPem,
		};

		return Task.FromResult(_keys.PublicKey);
	}

	public Task<string> PublicKeyAsync() => Task.FromResult(_keys?.PublicKey ?? string.Empty);

	public Task<string> PrivateKeyAsync() => Task.FromResult(_keys?.PrivateKeyPem ?? string.Empty);

	/// <summary>
	/// A factory reset, a restored backup, a cleared keystore. Reads back
	/// empty rather than throwing, which is what the real one does.
	/// </summary>
	public Task ClearAsync()
	{
		_keys = null;

		return Task.CompletedTask;
	}
}

/// <summary>
/// One message as Fellowship holds it: an id, and the payload in the
/// clear.
/// </summary>
public sealed record ServerMessage(long Id, Dictionary<string, object> Payload);

/// <summary>One recipient's row for a sent message: whether their phone said it had it, and whether they read it.</summary>
public sealed record RecipientRow(bool Received, bool Read);

/// <summary>The style and the switches, held in memory rather than in Preferences.</summary>
public sealed class FakeScreenChoices : IThemeChoice, IArrivalSound, IRecipientListing, IPullToRefresh
{
	public LinkStyle Style { get; set; }

	public bool Sound { get; set; } = true;

	public bool OnlyRegistered { get; set; } = true;

	public bool Pull { get; set; }

	bool IArrivalSound.Enabled
	{
		get => Sound;
		set => Sound = value;
	}

	bool IPullToRefresh.Enabled
	{
		get => Pull;
		set => Pull = value;
	}

	public void Play()
	{
	}
}

/// <summary>The device token, held in memory rather than in a keychain.</summary>
public sealed class FakeSessionStore : ISessionStore
{
	public DeviceSession? Session { get; set; } = new() { Token = "device-token", MemberId = 7, MemberName = "Dave B" };

	public int Clears { get; private set; }

	public Task<DeviceSession?> LoadAsync() => Task.FromResult(Session);

	public Task SaveAsync(DeviceSession session)
	{
		Session = session;

		return Task.CompletedTask;
	}

	public Task ClearAsync()
	{
		Clears++;
		Session = null;

		return Task.CompletedTask;
	}
}
