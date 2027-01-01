using CommunityToolkit.Mvvm.Messaging;
using Serilog;
using TheBleedingDeacons.Intergroup.Link.Models;
using TheBleedingDeacons.Intergroup.Link.Services.Interfaces;
using TheBleedingDeacons.Principle.Keys;

namespace TheBleedingDeacons.Intergroup.Link.Services;

/// <summary>
/// Fetches, opens and stores messages.
///
/// <para>This is the app's centre of gravity, and it lives in Link.Core
/// rather than in the app for the same reason Hand's alert loop does: it
/// is the part most worth testing, and a class that reached for
/// <c>SecureStorage</c> or <c>MainThread</c> could not be. Everything
/// platform-shaped arrives through an interface.</para>
///
/// <para><b>Push and poll converge here deliberately.</b> A pushed
/// envelope and a polled one are the same bytes in the same format, so
/// there is one <see cref="MessageEnvelope.Open"/> and one path into the history. The
/// alternative — a push handler that knows how to decrypt — is how the
/// two routes drift apart until a message displays differently depending
/// on how it arrived.</para>
///
/// <para><b>Push is the fast path, not the reliable one.</b> Nothing here
/// assumes a push arrived. A sync fetches everything above where the last
/// poll got to, and a push does not move that, so a message whose push was
/// dropped, delayed by Doze, or sent to a rotated FCM token is picked up
/// on the next pass regardless — even when a later message's push got
/// through first. See <see cref="IMessageStore.PollFromAsync"/> for how
/// that used to go wrong.</para>
/// </summary>
public sealed class MessageService : IMessageService
{
	/// <summary>
	/// The most ids one acknowledgement or one receipts request names —
	/// Fellowship's own cap, and the size of its largest poll page.
	/// </summary>
	internal const int IdsPerRequest = 200;

	/// <summary>
	/// The most inbox pages one sync walks through: 500 messages at
	/// Fellowship's default page. A handset further behind than that
	/// carries on from where it stopped on the next sync.
	/// </summary>
	public const int PagesPerSync = 10;

	/// <summary>How long what the directory said about senders is trusted before asking again.</summary>
	private const long SenderNamesLifetimeSeconds = 24 * 60 * 60;

	/// <inheritdoc />
	public bool KeyFaulted { get; private set; }

	private readonly IInboxClient _inbox;
	private readonly IOutboxClient _outbox;
	private readonly IDirectoryClient _directory;
	private readonly IMessageStore _history;
	private readonly ISenderNameStore _names;
	private readonly IDeviceKeyStore _keys;
	private readonly ISessionStore _sessions;

	public MessageService(
		IInboxClient inbox,
		IOutboxClient outbox,
		IDirectoryClient directory,
		IMessageStore history,
		ISenderNameStore names,
		IDeviceKeyStore keys,
		ISessionStore sessions)
	{
		_inbox = inbox ?? throw new ArgumentNullException(nameof(inbox));
		_outbox = outbox ?? throw new ArgumentNullException(nameof(outbox));
		_directory = directory ?? throw new ArgumentNullException(nameof(directory));
		_history = history ?? throw new ArgumentNullException(nameof(history));
		_names = names ?? throw new ArgumentNullException(nameof(names));
		_keys = keys ?? throw new ArgumentNullException(nameof(keys));
		_sessions = sessions ?? throw new ArgumentNullException(nameof(sessions));
	}

	public async Task<SyncResult> SyncAsync(CancellationToken cancellationToken = default)
	{
		var session = await _sessions.LoadAsync().ConfigureAwait(false);
		if (session is null || !session.IsSignedIn)
		{
			return SyncResult.Failed;
		}

		var since = await _history.PollFromAsync(cancellationToken).ConfigureAwait(false);

		// What this phone already has, so that a message collected again —
		// every pushed one is, once — is not counted as arriving twice.
		// Received is what chimes, and nothing new arrived.
		var known = (await _history.AllAsync(cancellationToken).ConfigureAwait(false))
			.Select(m => m.Id)
			.Concat((await _history.DeletedAsync(cancellationToken).ConfigureAwait(false)).Select(d => d.Id))
			.ToHashSet();

		var names = await _names.SenderNamesAsync(cancellationToken).ConfigureAwait(false);
		var askedDirectory = false;

		DeviceKeys? keys = null;
		var fetched = 0;
		var stored = 0;
		var received = 0;
		var unopened = 0;
		var unread = 0;

		for (var pages = 0; pages < PagesPerSync; pages++)
		{
			var page = await _inbox.FetchInboxAsync(session.Token, since, cancellationToken).ConfigureAwait(false);
			if (!page.Succeeded)
			{
				// Whatever earlier pages brought is already kept, and the
				// poll mark already past it, so the next sync carries on
				// from there rather than starting again.
				await SignOutIfRefusedAsync(page.Failure).ConfigureAwait(false);

				return SyncResult.FailedWith(page.Failure);
			}

			unread = page.Unread;

			if (page.Messages.Count == 0)
			{
				break;
			}

			keys ??= await _keys.LoadAsync(cancellationToken).ConfigureAwait(false);

			var opened = new List<LinkMessage>();
			var reached = since;

			foreach (var envelope in page.Messages)
			{
				fetched++;

				// The poll looks back over what it has already fetched, so
				// it can't miss a late arrival. Those aren't opened again, which
				// saves the work and can't disturb what the phone knows about them.
				if (known.Contains(envelope.Id))
				{
					reached = Math.Max(reached, envelope.Id);
					continue;
				}

				var message = MessageEnvelope.Open(envelope.Envelope, keys);
				if (message is null)
				{
					unopened++;
					continue;
				}

				if (IsForged(envelope, message))
				{
					// Not a key fault: the key worked. Stepped over like any other
					// bad envelope, and kept away from this member's history.
					reached = Math.Max(reached, envelope.Id);
					continue;
				}

				if (!askedDirectory && ShouldAskDirectory(names, message.SenderId))
				{
					askedDirectory = true;
					names = await RefreshSenderNamesAsync(session, names, cancellationToken).ConfigureAwait(false);
				}

				message = Named(envelope, message, names);

				opened.Add(message);

				// By the id the server pages on, and only for what opened.
				// A handset whose key has gone opens nothing, so its mark
				// stays where it was and a replaced key brings every one of
				// these back. One bad envelope among good ones is stepped
				// over, as it always was: the key evidently works, so asking
				// again would only fetch the same unreadable bytes.
				reached = Math.Max(reached, envelope.Id);

				if (known.Add(message.Id))
				{
					received++;
				}
			}

			if (opened.Count > 0)
			{
				// Saved before the mark moves, so a sync killed in between
				// fetches these again rather than skipping them.
				await _history.SaveAsync(opened, cancellationToken).ConfigureAwait(false);
				stored += opened.Count;
			}

			if (reached > since)
			{
				await _history.MarkPolledAsync(reached, cancellationToken).ConfigureAwait(false);
			}

			// Another page only when the server says there is one, and only
			// when this one moved the mark — otherwise the next request
			// would be this one again, word for word.
			if (!page.More || reached <= since)
			{
				break;
			}

			since = reached;
		}

		if (stored > 0)
		{
			Log.Information("Sync stored {Count} message(s), {Received} new; {Unread} unread", stored, received, unread);
		}

		if (unopened > 0)
		{
			// Told once per sync, not once per message: a handset whose
			// key has gone reports a fault, it does not report fifty.
			Log.Error(
				"{Unopened} of {Total} message(s) could not be opened; reporting a key fault",
				unopened,
				fetched);

			await _inbox.ReportKeyFaultAsync(session.Token, cancellationToken).ConfigureAwait(false);
		}

		// Said out loud even when nothing arrived, because a screen that
		// only ever hears about faults can never stop showing one.
		KeyFaulted = unopened > 0;
		WeakReferenceMessenger.Default.Send(new KeyFaultChanged(KeyFaulted));

		await ReportReceiptsAsync(session.Token, cancellationToken).ConfigureAwait(false);

		return new SyncResult
		{
			Received = received,
			Unread = unread,
			KeyFault = unopened > 0,
		};
	}

	public async Task<LinkMessage?> ReceivePushAsync(SealedMessage pushed, CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(pushed);

		var envelope = pushed;
		if (pushed.Envelope is null)
		{
			var fetched = await FetchPushedAsync(pushed, cancellationToken).ConfigureAwait(false);
			if (fetched.Gone)
			{
				return await KeepPushedAsync(
					pushed,
					LinkMessage.Unavailable(pushed.Id, pushed.SenderMemberId),
					cancellationToken).ConfigureAwait(false);
			}

			if (fetched.Message is null)
			{
				return null;
			}

			envelope = fetched.Message;
		}

		var keys = await _keys.LoadAsync(cancellationToken).ConfigureAwait(false);

		var message = MessageEnvelope.Open(envelope.Envelope, keys);
		if (message is null)
		{
			// Quiet on screen, not quiet in the log — those are different
			// decisions, and only the first one was ever intended. A push
			// that will not open is not a notification worth raising — the member would get "New
			// message" for something the app cannot show them — and the
			// next sync reports the key fault properly, with a session
			// token to hand. But it is the clearest evidence there is that
			// this handset's key and the intergroup's copy have parted
			// company, and before there was a log it left none.
			Log.Error(
				"A pushed message could not be opened{Detail}",
				keys is null ? "; this handset holds no keys" : string.Empty);

			return null;
		}

		return IsForged(envelope, message)
			? null
			: await KeepPushedAsync(envelope, message, cancellationToken).ConfigureAwait(false);
	}

	/// <summary>
	/// Ask for a message its push was too small to hold. From Firebase and never from
	/// WordPress, so that receiving goes on working while the intergroup's site is down.
	/// </summary>
	private async Task<InboxMessage> FetchPushedAsync(SealedMessage pushed, CancellationToken cancellationToken)
	{
		var session = await _sessions.LoadAsync().ConfigureAwait(false);
		if (session is null || !session.IsSignedIn)
		{
			return new InboxMessage();
		}

		var fetched = await _inbox.FetchMessageAsync(session.Token, pushed.Id, cancellationToken).ConfigureAwait(false);

		if (fetched.Gone)
		{
			Log.Warning("Pushed message {Id} has gone from the server", pushed.Id);
		}
		else if (fetched.Message is null)
		{
			Log.Warning("Pushed message {Id} could not be fetched; the next sync will collect it", pushed.Id);
		}

		return fetched;
	}

	private async Task<LinkMessage> KeepPushedAsync(SealedMessage envelope, LinkMessage message, CancellationToken cancellationToken)
	{
		// What the phone already knows, and no asking: a push has seconds, and WordPress
		// may be down. A sender it doesn't know keeps their sealed name.
		message = Named(
			envelope,
			message,
			await _names.SenderNamesAsync(cancellationToken).ConfigureAwait(false));

		await _history.SaveAsync([message], cancellationToken).ConfigureAwait(false);

		// Tell whoever is on screen. Without this the list goes on showing
		// what it loaded when the page appeared, which is wrong in exactly
		// the case that matters most — a message arriving while somebody is
		// looking at it.
		//
		// Sent after the save, so a subscriber that reloads from the history
		// finds the message there. Sent on this thread, which is a
		// background one and possibly the push service's: subscribers
		// marshal to the UI themselves rather than this guessing there is a
		// UI to marshal to.
		WeakReferenceMessenger.Default.Send(new MessageReceived(message));

		return message;
	}

	public async Task MarkReadAsync(long messageId, CancellationToken cancellationToken = default)
	{
		// Locally first, so the list stops showing it as unread whether or
		// not the network is there. The server is the authority on read
		// state across a member's devices, but it is not the authority on
		// whether this one should redraw.
		await _history.MarkReadAsync(messageId, cancellationToken).ConfigureAwait(false);

		var session = await _sessions.LoadAsync().ConfigureAwait(false);
		if (session is null || !session.IsSignedIn)
		{
			return;
		}

		await _inbox.MarkReadAsync(session.Token, messageId, cancellationToken).ConfigureAwait(false);
	}

	public async Task<SendResult> SendAsync(SendRequest request, CancellationToken cancellationToken = default)
	{
		var session = await _sessions.LoadAsync().ConfigureAwait(false);
		if (session is null || !session.IsSignedIn)
		{
			return SendResult.Failed("This device is not signed in.");
		}

		var result = await _outbox.SendAsync(session.Token, request, cancellationToken).ConfigureAwait(false);

		if (result.Succeeded)
		{
			// Kept at the moment of sending, because this is the only
			// moment the phone has the subject, the body and the names
			// together. Fellowship will answer counts about it later; it
			// will not hand the message back.
			await _history.SaveSentAsync(
				new SentMessage
				{
					Id = result.MessageId,
					Subject = request.Subject,
					Body = request.Body,
					To = request.To,
					ReplyToId = request.ReplyToId,
					CreatedAt = result.CreatedAt > 0 ? result.CreatedAt : DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
					Recipients = result.Recipients,
				},
				cancellationToken).ConfigureAwait(false);
		}

		return result;
	}

	/// <summary>
	/// The receipts half of a sync: say what this phone has, and ask what
	/// became of what it sent.
	///
	/// <para><b>Neither can fail the sync.</b> The inbox is what a sync is
	/// for, and it has already succeeded by the time this runs. A
	/// Fellowship too old to know about receipts answers both with a
	/// refusal, and a handset that reported "offline" over that would be
	/// wrong about the thing the member can see.</para>
	///
	/// <para><b>Acknowledged from here, for both routes.</b> A push handler
	/// has no session token, and the server cannot take a fetch for a
	/// receipt: a fetch is not an opening, and a pushed message is polled
	/// again only once the poll mark reaches it, which may be long after —
	/// so if the sync did not report it nothing would. The poll itself is
	/// still strictly exclusive. Anything held and not yet accepted is sent
	/// again on every pass until it is. A message that would not open was
	/// never held, so it is never acknowledged: a receipt for a message
	/// nobody can read would tell its sender it got there, about the one
	/// phone where it did not.</para>
	/// </summary>
	private async Task ReportReceiptsAsync(string token, CancellationToken cancellationToken)
	{
		var held = await _history.AllAsync(cancellationToken).ConfigureAwait(false);
		var unacknowledged = held.Where(m => !m.Acknowledged).Select(m => m.Id).Take(IdsPerRequest).ToList();

		if (unacknowledged.Count > 0
			&& await _inbox.MarkReceivedAsync(token, unacknowledged, cancellationToken).ConfigureAwait(false))
		{
			await _history.MarkAcknowledgedAsync(unacknowledged, cancellationToken).ConfigureAwait(false);
		}

		// Newest first, and only those still waiting on somebody. A message
		// everybody has read will not change again, so asking about it
		// would be a query per sync for nothing.
		var sent = await _history.SentAsync(cancellationToken).ConfigureAwait(false);
		var waiting = sent.Where(m => !m.Settled).Select(m => m.Id).Take(IdsPerRequest).ToList();

		if (waiting.Count == 0)
		{
			return;
		}

		var receipts = await _outbox.FetchReceiptsAsync(token, waiting, cancellationToken).ConfigureAwait(false);

		if (receipts is not { Count: > 0 })
		{
			return;
		}

		var changed = await _history.ApplyReceiptsAsync(receipts, cancellationToken).ConfigureAwait(false);
		if (changed.Count > 0)
		{
			WeakReferenceMessenger.Default.Send(new ReceiptsChanged(changed));
		}
	}

	/// <summary>
	/// Drop this handset's credentials, but only when the server actually
	/// refused it.
	///
	/// <para><b>The narrowness of this test is the whole point.</b> A
	/// network failure, a 500, a gateway having a moment — all ordinary,
	/// and the next sync tries again. A handset that signed itself out
	/// over any of them would leave the fellowship every time somebody
	/// drove through a tunnel, which is a worse fault than the one this
	/// exists to fix. Hand's alert loop draws the line in the same
	/// place.</para>
	///
	/// <para><b>The history stays.</b> Losing authorisation is far more
	/// often an administrator's change or a corrected email address than a
	/// phone in the wrong hands, and taking a member's correspondence away
	/// over a clerical fix would be the wrong default. The handset that
	/// signs in next is where that gets decided — see
	/// <see cref="IHistoryOwner.AdoptAsync"/>.</para>
	/// </summary>
	private async Task SignOutIfRefusedAsync(FellowshipFailure failure)
	{
		if (failure is not (FellowshipFailure.Unauthenticated or FellowshipFailure.NotEligible))
		{
			return;
		}

		Log.Warning("This handset is no longer authorised ({Failure}) - signing out", failure);

		await _sessions.ClearAsync().ConfigureAwait(false);

		// The keys go too. They can no longer receive anything, and
		// enrolment generates fresh ones on every sign-in regardless, so
		// keeping dead private keys on the handset buys nothing.
		await _keys.ClearAsync().ConfigureAwait(false);

		WeakReferenceMessenger.Default.Send(new AuthenticationLost(failure, ReasonFor(failure)));
	}

	/// <summary>
	/// What to tell the member.
	///
	/// <para>The two cases call for different things from whoever is
	/// reading them: one is "sign in again", the other is "the intergroup
	/// does not have you on its list, and that is what to go and sort
	/// out". Flattening them into one message is how a lapsed member
	/// spends an evening reinstalling an app that was never broken.</para>
	/// </summary>
	private static string ReasonFor(FellowshipFailure failure) => failure switch
	{
		FellowshipFailure.NotEligible =>
			"This phone has been signed out because the intergroup no longer has a member "
			+ "record for your address. Speak to your intergroup if that is wrong.",
		_ =>
			"This phone has been signed out. Sign in again to carry on receiving messages.",
	};

	/// <summary>
	/// The directory's name for whoever the server says sent this.
	///
	/// <para>The sealed name is only the sender's word, and a tampered app could seal any
	/// name. The id beside it comes from their sign-in. A sender the directory doesn't list,
	/// such as WordPress admin, keeps the sealed name.</para>
	/// </summary>
	private static LinkMessage Named(SealedMessage envelope, LinkMessage message, SenderNames names) =>
		names.Names.TryGetValue(envelope.SenderMemberId, out var name)
		&& !string.IsNullOrWhiteSpace(name)
			? message with { Sender = name }
			: message;

	private static bool ShouldAskDirectory(SenderNames names, long senderId) =>
		(senderId > 0 && !names.Names.ContainsKey(senderId))
		|| DateTimeOffset.UtcNow.ToUnixTimeSeconds() - names.FetchedAt > SenderNamesLifetimeSeconds;

	/// <summary>
	/// Ask the directory who everyone is. An empty answer means it couldn't be asked, so
	/// what the phone already knows stands. A sync never fails over this.
	/// </summary>
	/// <summary>
	/// Learn the directory's names, and this member's own, straight after a sign-in.
	///
	/// <para>Not part of the sign-in itself, so it doesn't hold it up. A failure leaves
	/// things as they were: the name arrives with the next sync that asks.</para>
	/// </summary>
	public async Task LearnNamesAsync(CancellationToken cancellationToken = default)
	{
		var session = await _sessions.LoadAsync().ConfigureAwait(false);
		if (session is null || !session.IsSignedIn)
		{
			return;
		}

		var current = await _names.SenderNamesAsync(cancellationToken).ConfigureAwait(false);
		await RefreshSenderNamesAsync(session, current, cancellationToken).ConfigureAwait(false);
	}

	private async Task<SenderNames> RefreshSenderNamesAsync(
		DeviceSession session,
		SenderNames current,
		CancellationToken cancellationToken)
	{
		var directory = await _directory.FetchDirectoryAsync(session.Token, cancellationToken).ConfigureAwait(false);
		if (directory.Members.Count == 0)
		{
			return current;
		}

		var names = new Dictionary<long, string>();
		foreach (var member in directory.Members)
		{
			names[member.Id] = member.Name;
		}

		var fetchedAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
		await _names.RememberSenderNamesAsync(names, fetchedAt, cancellationToken).ConfigureAwait(false);

		// The other thing only the directory knows: what this member is called, if they
		// enrolled while WordPress couldn't say.
		if (session.MemberName.Length == 0 && names.TryGetValue(session.MemberId, out var own))
		{
			await _sessions.SaveAsync(session with { MemberName = own }).ConfigureAwait(false);
		}

		return new SenderNames(names, fetchedAt);
	}

	/// <summary>
	/// Whether what is sealed disagrees with what the server recorded.
	///
	/// <para>A sender's phone does the sealing, so a member with a tampered app can seal any
	/// sender id. The server sets the outer one from their sign-in, and this is what stops
	/// them passing as someone else: a reply goes to the id, so it would otherwise go to the
	/// wrong person.</para>
	/// </summary>
	private static bool IsForged(SealedMessage envelope, LinkMessage message)
	{
		if (message.Id == envelope.Id && message.SenderId == envelope.SenderMemberId)
		{
			return false;
		}

		Log.Warning(
			"Refused message {Id}: sealed as {SealedId} from member {SealedSender}, but sent by member {Sender}",
			envelope.Id,
			message.Id,
			message.SenderId,
			envelope.SenderMemberId);

		return true;
	}
}
