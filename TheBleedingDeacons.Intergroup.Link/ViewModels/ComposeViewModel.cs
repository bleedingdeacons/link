using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TheBleedingDeacons.Intergroup.Link.Models;
using TheBleedingDeacons.Intergroup.Link.Services.Interfaces;

namespace TheBleedingDeacons.Intergroup.Link.ViewModels;

/// <summary>
/// Writing a message.
///
/// <para><b>Recipients are picked, never typed.</b> The list comes from
/// Fellowship's directory as names and opaque ids, and what goes back is
/// the ids. So this screen cannot address a message to somebody who is
/// not a member, cannot address one to a typo, and never holds anybody's
/// email address in the first place.</para>
///
/// <para><b>One list, any number of recipients.</b> Members and
/// committees sit together and are chosen by tapping; each becomes a chip
/// that can be removed. This replaced a pair of radios that made the
/// sender pick a scope before the screen would show them anything —
/// necessary while Fellowship refused a message addressed to a committee
/// and to named people at once, and pointless the moment it stopped
/// (2026-09-11). The server resolves the union and de-duplicates, so
/// somebody named who also sits on a chosen committee gets one copy.</para>
///
/// <para>Committees appear only when the site allows committee sends from
/// the app, which is off by default — Fellowship simply sends an empty
/// committee list, so there is nothing here to hide and no control to
/// grey out.</para>
/// </summary>
public sealed partial class ComposeViewModel : ObservableObject, IQueryAttributable
{
	private readonly IMessageService _messages;
	private readonly IDirectoryClient _directory;
	private readonly ISessionStore _sessions;
	private readonly IMessageReader _history;
	private readonly IRecipientListing _listing;

	/// <summary>The message being forwarded, until it has been quoted; then 0.</summary>
	private long _forwardId;

	/// <summary>
	/// The member a reply is addressed to, until they have been chosen;
	/// then 0. See <see cref="Replying"/>.
	/// </summary>
	private long _replyToMemberId;

	/// <summary>
	/// The new member a welcome is for, until it has been written in; then 0.
	/// See <see cref="Welcome"/>.
	/// </summary>
	private long _welcomeMemberId;

	public ComposeViewModel(
		IMessageService messages,
		IDirectoryClient directory,
		ISessionStore sessions,
		IMessageReader history,
		IRecipientListing listing)
	{
		_messages = messages;
		_directory = directory;
		_sessions = sessions;
		_history = history;
		_listing = listing;
	}

	/// <summary>
	/// Everyone the directory returned, before <see cref="Search"/> is
	/// applied. Held so filtering is a local operation rather than another
	/// request per keystroke — Link is handed the whole address book in one
	/// response, unlike Hand, whose member list is paged and searched
	/// server-side.
	/// </summary>
	private readonly List<Recipient> _all = [];

	/// <summary>
	/// What is actually on screen: <see cref="_all"/> narrowed by
	/// <see cref="Search"/>, minus whatever is already chosen.
	/// </summary>
	public ObservableCollection<Recipient> Candidates { get; } = [];

	/// <summary>
	/// Who this message is for. Rendered as chips above the list, each
	/// removable.
	/// </summary>
	/// <remarks>
	/// A collection rather than two nullable properties, which is what it
	/// replaced. Fellowship refused a message addressed to members and a
	/// committee together until 2026-09-11, so the screen had a radio and
	/// exactly one of either could be chosen; with that rule gone, the
	/// question "which list is showing?" is one the sender should never
	/// have to answer.
	/// </remarks>
	public ObservableCollection<Recipient> Chosen { get; } = [];

	/// <summary>
	/// Narrows the list as it is typed into. Never sent anywhere.
	/// </summary>
	[ObservableProperty]
	private string _search = string.Empty;

	[ObservableProperty]
	[NotifyCanExecuteChangedFor(nameof(SendCommand))]
	private string _subject = string.Empty;

	[ObservableProperty]
	[NotifyCanExecuteChangedFor(nameof(SendCommand))]
	private string _body = string.Empty;

	[ObservableProperty]
	[NotifyCanExecuteChangedFor(nameof(SendCommand))]
	private bool _busy;

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(HasError))]
	private string _error = string.Empty;

	/// <summary>
	/// The message being replied to, or 0. Set by navigation.
	/// </summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(IsReply))]
	private long _replyToId;

	[ObservableProperty]
	private string _replyToSubject = string.Empty;

	/// <summary>
	/// The subject of the message being forwarded, or empty. Only for the
	/// line at the top of the screen: a forward answers nothing, so there
	/// is no id to keep.
	/// </summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(IsForward))]
	private string _forwardingSubject = string.Empty;

	public bool IsForward => ForwardingSubject.Length > 0;

	public bool HasError => !string.IsNullOrEmpty(Error);

	public bool IsReply => ReplyToId > 0;

	/// <summary>Whether anything has been chosen yet, for the empty state.</summary>
	public bool HasChosen => Chosen.Count > 0;

	/// <summary>
	/// The inverse, as a property rather than a converter.
	///
	/// <para>This project has no inverse-bool converter and does not need
	/// one for a single screen; a second property is cheaper than a
	/// resource that every page then has to know about.</para>
	/// </summary>
	public bool HasChosenNothing => Chosen.Count == 0;

	/// <summary>
	/// Fill in the reply target, or the message being forwarded, when
	/// Compose was opened from a message.
	/// </summary>
	/// <remarks>
	/// A forward is only noted here and quoted in <see cref="LoadAsync"/>:
	/// the original has to be read from the history, which this cannot
	/// wait for, and its body is too long and too private to travel
	/// through a route.
	/// </remarks>
	public void ApplyQueryAttributes(IDictionary<string, object> query)
	{
		ArgumentNullException.ThrowIfNull(query);

		if (query.TryGetValue("forward", out var forward)
			&& long.TryParse(forward?.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var forwardId))
		{
			_forwardId = forwardId;
		}

		if (query.TryGetValue("replyTo", out var id) && long.TryParse(id?.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
		{
			ReplyToId = parsed;
		}

		// Only noted here. Choosing them needs the directory, which
		// LoadAsync fetches.
		if (query.TryGetValue("to", out var to)
			&& long.TryParse(to?.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var memberId))
		{
			_replyToMemberId = memberId;
		}

		// A welcome, from a card on the message list tapped twice. Addressed as a
		// reply is, and its greeting written in once the directory has named them.
		if (query.TryGetValue("welcome", out var welcome)
			&& long.TryParse(welcome?.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var newMemberId)
			&& newMemberId > 0)
		{
			_replyToMemberId = newMemberId;
			_welcomeMemberId = newMemberId;
			Subject = Welcome.Subject;
		}

		if (query.TryGetValue("subject", out var subject))
		{
			ReplyToSubject = subject?.ToString() ?? string.Empty;

			// Prefilled, not forced. "Re: …" is what somebody almost
			// always wants and occasionally does not.
			Subject = ReplyToSubject.StartsWith("Re:", StringComparison.OrdinalIgnoreCase)
				? ReplyToSubject
				: "Re: " + ReplyToSubject;
		}
	}

	[RelayCommand]
	public async Task LoadAsync()
	{
		await QuoteForwardAsync().ConfigureAwait(true);

		var session = await _sessions.LoadAsync().ConfigureAwait(true);
		if (session is null || !session.IsSignedIn)
		{
			return;
		}

		var directory = await _directory.FetchDirectoryAsync(session.Token).ConfigureAwait(true);

		_all.Clear();

		// All GSRs, then committees, then members. The order and when All
		// GSRs is offered are Recipient.FromDirectory's, where the specs
		// can reach them.
		_all.AddRange(Recipient.FromDirectory(directory));

		AddressReply();

		WriteWelcome();

		ApplySearch();
	}

	/// <summary>
	/// Choose whoever sent the message being answered, if the directory
	/// holds them and they can be sent to.
	/// </summary>
	/// <remarks>
	/// This runs once. LoadAsync runs every time the page appears, and a
	/// sender the member has already removed should not come back. The
	/// pointer is cleared only when the sender is actually chosen, so a
	/// directory that came back empty gets another try the next time the
	/// page appears.
	/// </remarks>
	private void AddressReply()
	{
		var addressee = Replying.Addressee(_all, _replyToMemberId);
		if (addressee is null)
		{
			return;
		}

		_replyToMemberId = 0;

		if (!IsChosen(addressee))
		{
			Chosen.Add(addressee);
			Changed();
		}
	}

	/// <summary>
	/// Start a welcome with a greeting that names them. Once, as a forward's quote
	/// is, so it doesn't overwrite what the member has started typing; and only when
	/// nothing is written yet.
	/// </summary>
	private void WriteWelcome()
	{
		var member = _all.FirstOrDefault(r => r.IsMember && r.MemberId == _welcomeMemberId);
		if (_welcomeMemberId <= 0 || member is null)
		{
			return;
		}

		_welcomeMemberId = 0;

		if (string.IsNullOrWhiteSpace(Body))
		{
			Body = new Welcome(member.MemberId, member.Name, default).Body;
		}
	}

	/// <summary>
	/// Start a forward from the message it passes on: <c>Fwd:</c> subject,
	/// the original quoted, nobody chosen, and no reply pointer. See
	/// <see cref="Forwarding"/>.
	/// </summary>
	private async Task QuoteForwardAsync()
	{
		if (_forwardId <= 0)
		{
			return;
		}

		var id = _forwardId;

		// Once. LoadAsync runs every time the page appears, and a member
		// who has started typing does not want the quote put back.
		_forwardId = 0;

		var received = await _history.AllAsync().ConfigureAwait(true);
		var sent = await _history.SentAsync().ConfigureAwait(true);

		var original = Conversations.Build(received, sent)
			.SelectMany(c => c.Messages)
			.FirstOrDefault(m => m.Id == id);

		if (original is null)
		{
			return;
		}

		var draft = Forwarding.Prefill(original);

		ReplyToId = 0;
		ReplyToSubject = string.Empty;
		ForwardingSubject = string.IsNullOrWhiteSpace(original.Subject) ? "(no subject)" : original.Subject;
		Subject = draft.Subject;
		Body = draft.Body;
	}

	/// <summary>
	/// Rebuild the visible list from the held one.
	///
	/// <para>Rebuilt rather than filtered in place, and it drops whatever
	/// is already chosen: a name in the list and the same name in a chip
	/// above it invites a second tap that does nothing.</para>
	///
	/// <para>Members with no registered device are dropped here too, when
	/// the setting asks for it, and only here: <see cref="_all"/> keeps
	/// the whole address book. Nothing lost by that, because
	/// <see cref="Replying"/> will not address a reply to somebody with no
	/// device either way, so hiding them changes what is shown and nothing
	/// about who can be sent to.</para>
	/// </summary>
	private void ApplySearch()
	{
		var term = Search.Trim();
		var onlyRegistered = _listing.OnlyRegistered;

		Candidates.Clear();
		foreach (var candidate in _all)
		{
			if (candidate.IsListed(onlyRegistered) && candidate.Matches(term) && !IsChosen(candidate))
			{
				Candidates.Add(candidate);
			}
		}
	}

	private bool IsChosen(Recipient recipient) =>
		Chosen.Any(c => string.Equals(c.Key, recipient.Key, StringComparison.Ordinal));

	partial void OnSearchChanged(string value) => ApplySearch();

	/// <summary>
	/// Add a recipient, from a tap on the list.
	/// </summary>
	/// <remarks>
	/// <para>The search box is cleared as well. Somebody who typed "sec" to
	/// find the Secretary is, the moment they have them, looking at a list
	/// narrowed by a word that has nothing to do with whoever they want
	/// next.</para>
	///
	/// <para><b>A member with no registered device is refused here</b>, not
	/// only greyed out in the list. The page stops the tap too, but this is
	/// the rule, and the one a test can hold.</para>
	/// </remarks>
	[RelayCommand]
	private void Choose(Recipient? recipient)
	{
		if (recipient is null || !recipient.HasDevice || IsChosen(recipient))
		{
			return;
		}

		Chosen.Add(recipient);
		Search = string.Empty;

		// OnSearchChanged only fires when the value actually changes, and
		// it usually has not — the list still has to lose the row that
		// just became a chip.
		ApplySearch();

		Changed();
	}

	/// <summary>Remove a recipient, from the × on its chip.</summary>
	[RelayCommand]
	private void Drop(Recipient? recipient)
	{
		if (recipient is null)
		{
			return;
		}

		var held = Chosen.FirstOrDefault(c => string.Equals(c.Key, recipient.Key, StringComparison.Ordinal));
		if (held is null)
		{
			return;
		}

		Chosen.Remove(held);
		ApplySearch();

		Changed();
	}

	private void Changed()
	{
		OnPropertyChanged(nameof(HasChosen));
		OnPropertyChanged(nameof(HasChosenNothing));
		SendCommand.NotifyCanExecuteChanged();
	}

	[RelayCommand(CanExecute = nameof(CanSend))]
	private async Task SendAsync()
	{
		Busy = true;
		Error = string.Empty;

		try
		{
			// Every kind of recipient, from one set of chips. Fellowship
			// resolves the union and de-duplicates, so somebody who is named
			// and also sits on a chosen committee, or is a GSR, gets one copy.
			var result = await _messages.SendAsync(new SendRequest
			{
				Subject = Subject,
				Body = Body,
				ReplyToId = ReplyToId,
			}.AddressedTo(Chosen)).ConfigureAwait(true);

			if (!result.Succeeded)
			{
				Error = result.Error;
				return;
			}

			// Worth stopping for: a member with no phone never gets this message.
			if (result.Shortfall.Length > 0)
			{
				await Shell.Current.DisplayAlertAsync("Message sent", result.Shortfall, "OK").ConfigureAwait(true);
			}

			await Shell.Current.GoToAsync("..").ConfigureAwait(true);
		}
		finally
		{
			Busy = false;
		}
	}

	/// <summary>
	/// A message needs something to say and somebody to say it to.
	///
	/// <para>The audience check is not just tidiness: Fellowship refuses a
	/// send from a handset with no audience, on the grounds that
	/// addressing the whole fellowship is a broadcast and belongs to
	/// whoever holds the capability in WordPress. Better to grey the
	/// button than to explain a 400.</para>
	/// </summary>
	private bool CanSend() =>
		!Busy
		&& !string.IsNullOrWhiteSpace(Subject)
		&& !string.IsNullOrWhiteSpace(Body)
		&& Chosen.Count > 0;
}
