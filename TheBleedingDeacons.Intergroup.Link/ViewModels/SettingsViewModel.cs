using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using TheBleedingDeacons.Intergroup.Link.Models;
using TheBleedingDeacons.Intergroup.Link.Services;
using TheBleedingDeacons.Intergroup.Link.Support;
using TheBleedingDeacons.Intergroup.Link.Services.Interfaces;

namespace TheBleedingDeacons.Intergroup.Link.ViewModels;

/// <summary>
/// Who this handset is signed in as, and the three things a member can do
/// about it.
/// </summary>
public sealed partial class SettingsViewModel : ObservableObject
{
	private readonly DeviceAuthService _auth;
	private readonly ISessionStore _sessions;
	private readonly IMessageReader _history;
	private readonly IMessageRemoval _removal;
	private readonly IHistoryOwner _owner;
	private readonly IPushRegistrar _registrar;
	private readonly INotificationPermission _notifications;
	private readonly IArrivalSound _sound;
	private readonly IRecipientListing _listing;
	private readonly ILoggingSource _config;
	private readonly IThemeChoice _theme;
	private readonly IPullToRefresh _pull;
	private readonly ICompactScreens _screens;
	private readonly FingerprintSignIn _fingerprint;
	private readonly MessageBackup _backup;
	private readonly IBackupFiles _backupFiles;

	/// <summary>
	/// True while <see cref="LoadAsync"/> is putting the switch where the
	/// stored state says, so that doing so does not raise the sheet.
	/// </summary>
	private bool _readingFingerprint;

	/// <summary>Who is signed in, for the date of their last backup.</summary>
	private long _memberId;

	/// <summary>The backup chosen in the picker, while its passphrase is being asked for.</summary>
	private byte[]? _chosenBackup;

	public SettingsViewModel(
		DeviceAuthService auth,
		ISessionStore sessions,
		IMessageReader history,
		IMessageRemoval removal,
		IHistoryOwner owner,
		IPushRegistrar registrar,
		INotificationPermission notifications,
		IArrivalSound sound,
		IRecipientListing listing,
		ILoggingSource config,
		IThemeChoice theme,
		IPullToRefresh pull,
		ICompactScreens screens,
		FingerprintSignIn fingerprint,
		MessageBackup backup,
		IBackupFiles backupFiles,
		IMessageService messages)
	{
		_fingerprint = fingerprint;
		_backup = backup;
		_backupFiles = backupFiles;
		_auth = auth;
		_sessions = sessions;
		_history = history;
		_removal = removal;
		_owner = owner;
		_registrar = registrar;
		_notifications = notifications;
		_sound = sound;
		_soundOn = sound.Enabled;
		_listing = listing;
		_onlyRegistered = listing.OnlyRegistered;
		_config = config;
		_theme = theme;
		_style = theme.Style;
		_pull = pull;
		_pullToRefresh = pull.Enabled;
		_screens = screens;
		_compact = screens.Enabled;

		// The recovery is hidden until there is something to recover
		// from. It asks a member to sign in again, which is a great deal
		// of screen for a fault most of them will never meet.
		//
		// WeakReferenceMessenger holds this weakly and this view model
		// lives as long as the app, so there is nothing to unregister.
		WeakReferenceMessenger.Default.Register<KeyFaultChanged>(this, (_, fault) =>
		{
			KeyFault = fault.Faulted;

			if (!fault.Faulted)
			{
				// Fixed, or never really broken. Fold the choices away
				// rather than leaving a member halfway through a sign-in
				// for a problem that has gone.
				ReplacingKey = false;
			}
		});

		// The first visit to Settings makes this, usually after the sync
		// that found the fault. Read last, so nothing sent meanwhile is missed.
		KeyFault = messages.KeyFaulted;
	}

	/// <summary>
	/// Whether a message arriving with the app open makes a noise.
	///
	/// <para>Read once into the backing field at construction and written
	/// straight through on change, rather than proxying the preference on
	/// every get: this drives a Switch, which reads it more often than
	/// anybody toggles it.</para>
	///
	/// <para>A fellowship phone sits in meetings. Somewhere to turn this
	/// off is not a nicety.</para>
	/// </summary>
	/// <summary>
	/// Whether the last sync found something it could not open.
	///
	/// <para>The whole recovery card hangs off this. Discovered from the
	/// sync rather than asked of the server, so Settings and the message
	/// list cannot disagree about whether there is a problem.</para>
	/// </summary>
	[ObservableProperty]
	private bool _keyFault;

	/// <summary>
	/// Whether the recovery has been confirmed and is asking for a
	/// credential. False the rest of the time, which is nearly always.
	/// </summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(NotReplacingKey))]
	private bool _replacingKey;

	/// <summary>
	/// The inverse, for the button that opens the recovery. A property
	/// rather than a converter: one bool used once does not earn a
	/// resource entry and a lookup in the XAML.
	/// </summary>
	public bool NotReplacingKey => !ReplacingKey;

	/// <summary>Whether this build can raise Apple's sheet at all.</summary>
	public bool IsAppleAvailable => _auth.IsAppleAvailable;

	/// <summary>Whether to offer Google: on Android only, as on the sign-in page.</summary>
	public bool IsGoogleOffered => _auth.IsGoogleOffered;

	/// <summary>The address, for the password route into recovery.</summary>
	[ObservableProperty]
	private string _keyEmail = string.Empty;

	/// <summary>
	/// The password, for the same. Cleared the moment it has been sent —
	/// there is no "remember me" here for the same reason there is none
	/// on the sign-in screen.
	/// </summary>
	[ObservableProperty]
	private string _keyPassword = string.Empty;

	[ObservableProperty]
	private bool _soundOn;

	partial void OnSoundOnChanged(bool value) => _sound.Enabled = value;

	/// <summary>
	/// Whether Compose lists only members with Link registered. Read once
	/// and written straight through, as <see cref="SoundOn"/> is. See
	/// <see cref="IRecipientListing"/>.
	/// </summary>
	[ObservableProperty]
	private bool _onlyRegistered;

	partial void OnOnlyRegisteredChanged(bool value) => _listing.OnlyRegistered = value;

	/// <summary>
	/// Whether pulling the message list down checks for new messages. Read
	/// once and written straight through, as <see cref="SoundOn"/> is; the
	/// list picks it up when it is next shown. See <see cref="IPullToRefresh"/>.
	/// </summary>
	[ObservableProperty]
	private bool _pullToRefresh;

	partial void OnPullToRefreshChanged(bool value) => _pull.Enabled = value;

	/// <summary>
	/// Which of the styles the app is drawn in. Read once and written
	/// straight through, as <see cref="SoundOn"/> is; writing it repaints
	/// this page and everything under it there and then. See
	/// <see cref="IThemeChoice"/>.
	/// </summary>
	[ObservableProperty]
	private LinkStyle _style;

	partial void OnStyleChanged(LinkStyle value) => _theme.Style = value;

	/// <summary>
	/// Whether the screens are compact. Read once and written straight
	/// through, as <see cref="Style"/> is, and this page changes with it. The
	/// words chosen in code have to be asked for again; the rest follow the
	/// layout. See <see cref="ICompactScreens"/>.
	/// </summary>
	[ObservableProperty]
	private bool _compact;

	partial void OnCompactChanged(bool value)
	{
		_screens.Enabled = value;

		OnPropertyChanged(nameof(PushDetail));
		OnPropertyChanged(nameof(HasPushDetail));
		OnPropertyChanged(nameof(BackupIs));
		OnPropertyChanged(nameof(BackupHolds));
		OnPropertyChanged(nameof(BackupForgotten));
	}

	/// <summary>
	/// Whether this phone reads fingerprints at all. The switch is hidden
	/// on one that does not, rather than shown and refusing.
	/// </summary>
	[ObservableProperty]
	private bool _fingerprintAvailable;

	/// <summary>
	/// Whether fingerprint sign-in is on. Turning it on raises the sheet,
	/// and only a matched finger leaves it on. See <see cref="FingerprintSignIn"/>.
	/// </summary>
	[ObservableProperty]
	private bool _fingerprintOn;

	partial void OnFingerprintOnChanged(bool value)
	{
		if (_readingFingerprint || value == _fingerprint.IsEnabled)
		{
			return;
		}

		if (value)
		{
			_ = TurnFingerprintOnAsync();
		}
		else
		{
			_fingerprint.Forget();
			RefreshSignOut();
		}
	}

	/// <summary>
	/// Whether Sign out locks, leaving the phone on the list, or removes it.
	/// Drives which buttons show and what they say.
	/// </summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(SignOutDetail))]
	private bool _signOutLocks;

	/// <summary>What Sign out does, under the button, in the words of whichever it is.</summary>
	public string SignOutDetail => SignOutLocks
		? "This phone stays on the intergroup's list and messages keep arriving. Your fingerprint gets you back in."
		: "This phone stops receiving messages, and the messages held on it are deleted.";

	[ObservableProperty]
	private string _memberName = string.Empty;

	[ObservableProperty]
	private int _held;

	[ObservableProperty]
	private bool _busy;

	/// <summary>
	/// Whether push is available in this build and enabled on this phone,
	/// as one thing the screen can draw.
	///
	/// <para>Link had nothing here at all: the one screen a member goes to
	/// when messages seem slow said nothing about the mechanism that makes
	/// them fast. See <see cref="PushStatus"/> for why it is four states
	/// rather than a tick.</para>
	///
	/// <para>Flattened onto three properties rather than left as a nested
	/// binding path, because this project compiles its XAML bindings and
	/// escalates the diagnostics that fire when one cannot be compiled —
	/// see the csproj. Shallow paths are what keeps that gate quiet.</para>
	/// </summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(PushHeadline))]
	[NotifyPropertyChangedFor(nameof(PushDetail))]
	[NotifyPropertyChangedFor(nameof(HasPushDetail))]
	[NotifyPropertyChangedFor(nameof(PushIndicatorColour))]
	private PushStatus _push = PushStatus.Unknown;

	public string PushHeadline => Push.Headline;

	public string PushDetail => _screens.Say(Push.Detail, Push.Brief);

	public bool HasPushDetail => PushDetail.Length > 0;

	public string PushIndicatorColour => Push.IndicatorColour;

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(HasNotice))]
	private string _notice = string.Empty;

	public bool HasNotice => !string.IsNullOrEmpty(Notice);

	/// <summary>When the last backup was, on the line under the buttons. See <see cref="Support.LastBackup"/>.</summary>
	[ObservableProperty]
	private string _lastBackup = string.Empty;

	/// <summary>What a backup is, in <see cref="MessageBackup"/>'s words, as the two below are.</summary>
	public string BackupIs => _screens.Say(MessageBackup.OutsideLink, MessageBackup.OutsideLinkBriefly);

	public string BackupHolds => _screens.Say(MessageBackup.HoldsTheKey, MessageBackup.HoldsTheKeyBriefly);

	public string BackupForgotten => _screens.Say(MessageBackup.ForgottenPassphrase, MessageBackup.ForgottenPassphraseBriefly);

	/// <summary>Whether a passphrase for a new backup is being asked for.</summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(NoBackupOpen))]
	private bool _backingUp;

	/// <summary>Whether the passphrase of a chosen backup is being asked for.</summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(NoBackupOpen))]
	private bool _restoring;

	/// <summary>Whether the two buttons that start these should show.</summary>
	public bool NoBackupOpen => !BackingUp && !Restoring;

	/// <summary>
	/// The passphrase for a new backup. Never stored, and cleared the moment
	/// it has been used, as a password is on the sign-in screen.
	/// </summary>
	[ObservableProperty]
	private string _backupPassphrase = string.Empty;

	/// <summary>The same, typed a second time.</summary>
	[ObservableProperty]
	private string _backupPassphraseAgain = string.Empty;

	/// <summary>The passphrase of the backup being restored, held no longer than the others.</summary>
	[ObservableProperty]
	private string _restorePassphrase = string.Empty;

	/// <summary>
	/// What came of a backup or a restore, beside the buttons. Separate from
	/// <see cref="Notice"/>, which sits at the far end of a long page, because
	/// "the passphrase may be wrong" has to be seen by whoever just typed it.
	/// </summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(HasBackupNotice))]
	private string _backupNotice = string.Empty;

	public bool HasBackupNotice => !string.IsNullOrEmpty(BackupNotice);

	/// <summary>
	/// Which build is running, in Hand's words and Hand's order: version,
	/// build number, when it was made, which runtime.
	///
	/// <para>A plain get rather than an observable property. Nothing about
	/// it can change while the process lives, so raising change
	/// notifications for it would be notifying nobody about nothing.</para>
	///
	/// <para><b>Instance, not static</b>, which is why the analyser is
	/// silenced rather than obeyed. Hand made it static once and the label
	/// on its settings screen went blank: a XAML Binding resolves against
	/// the BindingContext <i>instance</i> and cannot see static members, so
	/// it binds to nothing. It fails silently in both directions - no
	/// warning, because a binding to a missing member is only a compile
	/// error when the compiler can prove the type, and nothing to notice on
	/// screen, because an empty label looks like an empty label.</para>
	/// </summary>
#pragma warning disable S2325 // See above: static breaks the binding.
	public string Build => BuildInfo.Summary;

	/// <summary>
	/// The MAUI version, on its own line at the foot of the page. Instance
	/// for the same reason as <see cref="Build"/>.
	/// </summary>
	public string Maui => BuildInfo.Maui;
#pragma warning restore S2325

	/// <summary>
	/// When this handset last heard from Freedom, under the build and for
	/// the same reader. See <see cref="LastRetrieved"/>.
	///
	/// <para>Re-read on every visit, not once: a start while Settings was
	/// away may have retrieved it since.</para>
	/// </summary>
	[ObservableProperty]
	private string _configRetrieved = string.Empty;

	[RelayCommand]
	public async Task LoadAsync()
	{
		var session = await _sessions.LoadAsync().ConfigureAwait(true);
		MemberName = session?.MemberName ?? string.Empty;
		_memberId = session?.MemberId ?? 0;

		var held = await _history.AllAsync().ConfigureAwait(true);
		Held = held.Count;

		LastBackup = Support.LastBackup.Describe(_backupFiles.LastBackup(_memberId)?.ToLocalTime());

		var retrieved = await _config.LastRetrievedAsync().ConfigureAwait(true);
		ConfigRetrieved = LastRetrieved.Describe(retrieved?.ToLocalTime());

		RefreshSignOut();

		await RefreshPushAsync().ConfigureAwait(true);
	}

	/// <summary>
	/// Put the fingerprint switch and the sign-out buttons where the stored
	/// state and the phone say. Asked on every visit: fingerprints can be
	/// added or deleted in the phone's settings while Link is away.
	/// </summary>
	private void RefreshSignOut()
	{
		_readingFingerprint = true;

		try
		{
			FingerprintAvailable = _fingerprint.IsAvailable;
			FingerprintOn = _fingerprint.IsEnabled;
			SignOutLocks = _fingerprint.CanLock;
		}
		finally
		{
			_readingFingerprint = false;
		}
	}

	private async Task TurnFingerprintOnAsync()
	{
		Notice = string.Empty;

		var result = await _fingerprint.SetUpAsync().ConfigureAwait(true);

		if (!result.Confirmed && result.Outcome != FingerprintOutcome.Cancelled)
		{
			Notice = string.IsNullOrEmpty(result.Detail)
				? "Fingerprint sign-in could not be set up on this phone."
				: result.Detail;
		}

		RefreshSignOut();
	}

	/// <summary>
	/// Work out whether push is both available and enabled, and say so.
	///
	/// <para>Read on every visit rather than cached. The state that most
	/// needs correcting is fixed somewhere other than in Link — a member
	/// switches notifications back on from the phone's own settings — so
	/// somebody who has just gone and done that must find this agreeing
	/// with them when they come back.</para>
	///
	/// <para>The registration half is
	/// <see cref="DeviceAuthService.PushRegistered"/>, which is whether
	/// the intergroup accepted a token, not whether this phone holds one.
	/// Those disagree in the case worth catching.</para>
	/// </summary>
	private async Task RefreshPushAsync()
	{
		// ConfigureAwait(true): the property set below drives a label and a
		// coloured dot on screen.
		var permitted = await _notifications.IsGrantedAsync().ConfigureAwait(true);

		Push = new PushStatus(
			Supported: _registrar.Supported,
			Permitted: permitted,
			Registered: _auth.PushRegistered);
	}

	/// <summary>
	/// Clear the messages held on this handset.
	///
	/// <para><b>The confirmation says what it actually does</b>, because
	/// "clear history" reads to most people as "delete the messages" and
	/// it is not that at all. Other people still have their copies,
	/// nothing is unsent, and the intergroup's own record is untouched.
	/// Saying so is the difference between a member who uses this to tidy
	/// up and one who uses it believing they have recalled something.</para>
	///
	/// <para>What it no longer says is that the messages come back on the
	/// next sync. They did, within seconds, because the poll asked for
	/// everything above the highest id held and a cleared store held
	/// none — so the warning was accurate and the button was useless.
	/// <see cref="IMessageRemoval.ClearAsync"/> now leaves a mark behind
	/// and cleared messages stay cleared.</para>
	/// </summary>
	[RelayCommand]
	private async Task ClearHistoryAsync()
	{
		var page = Application.Current?.Windows.FirstOrDefault()?.Page;
		if (page is null)
		{
			return;
		}

		var confirmed = await page.DisplayAlertAsync(
			"Clear messages on this phone?",
			_screens.Say(
				"This deletes the copies held on this handset. They will not come back unless Link is uninstalled and installed again. "
					+ "It does not unsend anything — "
					+ "everyone else still has theirs, and the intergroup keeps its own record.",
				"They won't come back unless you reinstall Link. "
					+ "Nothing is unsent: everyone else keeps their copy, and the intergroup its record."),
			"Clear",
			"Keep them").ConfigureAwait(true);

		if (!confirmed)
		{
			return;
		}

		await _removal.ClearAsync().ConfigureAwait(true);
		await LoadAsync().ConfigureAwait(true);

		Notice = "The messages held on this phone have been cleared.";
	}

	/// <summary>
	/// Start a backup: the finger first if fingerprint sign-in is on, then
	/// the passphrase. A copy of the messages is about to leave Link, so
	/// whoever is holding an unlocked phone does not get to make one unasked.
	/// </summary>
	[RelayCommand]
	private async Task StartBackupAsync()
	{
		BackupNotice = string.Empty;

		var confirmed = await _fingerprint.ConfirmBackupAsync().ConfigureAwait(true);

		if (!confirmed.Confirmed)
		{
			// A closed sheet is the member's own doing, and they know.
			if (confirmed.Outcome != FingerprintOutcome.Cancelled)
			{
				BackupNotice = string.IsNullOrEmpty(confirmed.Detail)
					? "This phone could not confirm it is you, so no backup was made."
					: confirmed.Detail;
			}

			return;
		}

		BackingUp = true;
	}

	/// <summary>
	/// Seal the backup and hand it to the share sheet.
	///
	/// <para>The date is written once the sheet has been raised, which is as
	/// much as this phone can ever know. See <see cref="IBackupFiles"/>.</para>
	/// </summary>
	[RelayCommand]
	private async Task MakeBackupAsync()
	{
		var problem = BackupFile.PassphraseProblem(BackupPassphrase, BackupPassphraseAgain);
		if (problem is not null)
		{
			BackupNotice = problem;
			return;
		}

		Busy = true;
		BackupNotice = string.Empty;

		try
		{
			var made = await _backup.MakeAsync(BackupPassphrase).ConfigureAwait(true);

			BackupPassphrase = string.Empty;
			BackupPassphraseAgain = string.Empty;

			if (made is null)
			{
				BackupNotice = "A backup could not be made. Sign out and back in, then try again.";
				return;
			}

			if (!await _backupFiles.ShareAsync(made.FileName, made.File).ConfigureAwait(true))
			{
				BackupNotice = "This phone would not open somewhere to save the backup, so none was saved.";
				return;
			}

			_backupFiles.RememberBackup(made.MemberId, made.At);
			LastBackup = Support.LastBackup.Describe(_backupFiles.LastBackup(made.MemberId)?.ToLocalTime());

			BackingUp = false;
			BackupNotice = "Your backup is ready to save. Put it somewhere you will be able to find it.";
		}
		finally
		{
			Busy = false;
		}
	}

	/// <summary>Choose a backup. The passphrase is asked for once there is one to open.</summary>
	[RelayCommand]
	private async Task StartRestoreAsync()
	{
		BackupNotice = string.Empty;

		_chosenBackup = await _backupFiles.PickAsync().ConfigureAwait(true);

		Restoring = _chosenBackup is not null;
	}

	/// <summary>
	/// Open the chosen backup and take it in.
	///
	/// <para>A wrong passphrase leaves the question open, so the member can
	/// try again without choosing the file a second time. Every other answer
	/// ends it.</para>
	/// </summary>
	[RelayCommand]
	private async Task RestoreBackupAsync()
	{
		if (_chosenBackup is not { } file)
		{
			return;
		}

		Busy = true;
		BackupNotice = string.Empty;

		try
		{
			var result = await _backup.RestoreAsync(file, RestorePassphrase).ConfigureAwait(true);

			RestorePassphrase = string.Empty;
			BackupNotice = result.Message;

			if (result.Outcome == BackupRestoreOutcome.CouldNotOpen)
			{
				return;
			}

			_chosenBackup = null;
			Restoring = false;

			if (!result.Succeeded)
			{
				return;
			}

			// Back on the main thread here, which a style needs. Each of these
			// also moves the switch on the screen in front of the member.
			_backup.ApplySettings(result.Settings);
			Style = _theme.Style;
			SoundOn = _sound.Enabled;
			OnlyRegistered = _listing.OnlyRegistered;
			PullToRefresh = _pull.Enabled;
			Compact = _screens.Enabled;

			if (result.MadeAt is { } madeAt)
			{
				_backupFiles.RememberBackup(_memberId, madeAt);
			}

			await LoadAsync().ConfigureAwait(true);
		}
		finally
		{
			Busy = false;
		}
	}

	/// <summary>
	/// Fold a backup or a restore away and forget what was typed for it. The
	/// Cancel buttons, and the page going off screen: this view model outlives
	/// the page, and a passphrase must not sit in it until the next visit.
	/// </summary>
	[RelayCommand]
	public void CancelBackup()
	{
		BackingUp = false;
		Restoring = false;
		BackupPassphrase = string.Empty;
		BackupPassphraseAgain = string.Empty;
		RestorePassphrase = string.Empty;
		BackupNotice = string.Empty;
		_chosenBackup = null;
	}

	/// <summary>
	/// Recover from "my messages will not open".
	///
	/// <para>Replaces the keypair and tells Fellowship the new public
	/// half. The device row and its place in the intergroup's list
	/// survive, so nobody has to re-enrol — and the messages come back.
	/// Fellowship holds bodies in plain text and seals them afresh on
	/// every fetch, so once the new key is presented the next sync
	/// re-delivers everything still inside the retention window. What is
	/// genuinely lost is what the server has already swept, and any push
	/// sealed and sent before the key changed.</para>
	///
	/// <para><b>It asks the member to sign in again, and that is not
	/// ceremony.</b> Substituting the key on a device row is enough to
	/// have every retained message re-sealed to it, so Fellowship refuses
	/// to do it on a device token alone. This step gathers the proof it
	/// wants. Proof of possession of the <i>old</i> key would be tidier
	/// and cannot work: this flow exists precisely because that key is
	/// gone.</para>
	///
	/// <para>Opening the choices is a separate step from using one, so a
	/// member who taps the button out of curiosity has not started
	/// anything.</para>
	/// </summary>
	[RelayCommand]
	private async Task StartKeyReplacementAsync()
	{
		var page = Application.Current?.Windows.FirstOrDefault()?.Page;
		if (page is null)
		{
			return;
		}

		var confirmed = await page.DisplayAlertAsync(
			"Fix messages that will not open?",
			_screens.Say(
				"This gives the intergroup a new key for this phone, and asks you to sign in again to prove "
					+ "it is you. Messages the intergroup still holds will arrive again on the next sync. "
					+ "Anything older than it keeps, and any notification already sent, cannot be recovered.",
				"You sign in again, and messages the intergroup still holds arrive again. Older ones can't be recovered."),
			"Continue",
			"Cancel").ConfigureAwait(true);

		ReplacingKey = confirmed;
		Notice = string.Empty;
	}

	[RelayCommand]
	private void CancelKeyReplacement()
	{
		ReplacingKey = false;
		KeyPassword = string.Empty;
	}

	[RelayCommand]
	private async Task ReplaceKeyWithGoogleAsync() =>
		await ReplaceAsync(() => _auth.ReplaceKeyWithGoogleAsync()).ConfigureAwait(true);

	[RelayCommand]
	private async Task ReplaceKeyWithAppleAsync() =>
		await ReplaceAsync(() => _auth.ReplaceKeyWithAppleAsync()).ConfigureAwait(true);

	[RelayCommand]
	private async Task ReplaceKeyWithPasswordAsync()
	{
		await ReplaceAsync(() => _auth.ReplaceKeyWithPasswordAsync(KeyEmail, KeyPassword)).ConfigureAwait(true);

		// Held only as long as it takes to send, as on the sign-in screen.
		KeyPassword = string.Empty;
	}

	/// <summary>
	/// The shared half of replacing a key, whichever credential proved it.
	/// </summary>
	private async Task ReplaceAsync(Func<Task<RotateKeyResult>> replace)
	{
		Busy = true;
		Notice = string.Empty;

		try
		{
			var result = await replace().ConfigureAwait(true);

			if (result.Succeeded)
			{
				ReplacingKey = false;
				KeyPassword = string.Empty;
				Notice = "This phone has a new key. Your messages will arrive again on the next sync.";

				return;
			}

			// An empty error is a cancelled sign-in — a dismissed sheet.
			// The member knows what they did.
			Notice = result.Error;
		}
		finally
		{
			Busy = false;
		}
	}

	/// <summary>
	/// Sign out: behind the fingerprint if it is set up, the whole way if
	/// it is not.
	///
	/// <para>Behind a fingerprint nothing leaves the phone. The enrolment,
	/// the keypair and the history stay, messages keep arriving, and the
	/// next way in is the finger. See <see cref="FingerprintSignIn"/>.
	/// Without one there is nothing to come back in with but a full
	/// sign-in, so it is <see cref="RemovePhoneAsync"/>, as it always
	/// was.</para>
	/// </summary>
	[RelayCommand]
	private async Task SignOutAsync()
	{
		if (!_fingerprint.CanLock)
		{
			await RemovePhoneAsync().ConfigureAwait(true);
			return;
		}

		var page = Application.Current?.Windows.FirstOrDefault()?.Page;
		if (page is null)
		{
			return;
		}

		var confirmed = await page.DisplayAlertAsync(
			"Sign out?",
			_screens.Say(
				"Your fingerprint gets you back in. This phone stays on the intergroup's list, so messages keep arriving "
					+ "and stay on it. To take it off the list, use Remove this phone instead.",
				"Messages keep arriving, and your fingerprint gets you back in. To stop them, use Remove this phone instead."),
			"Sign out",
			"Cancel").ConfigureAwait(true);

		if (!confirmed || !_fingerprint.Lock())
		{
			return;
		}

		if (Shell.Current is AppShell shell)
		{
			await shell.RefreshAsync().ConfigureAwait(true);
		}
	}

	/// <summary>
	/// Take this phone off the intergroup's list, and the local copies
	/// with it.
	///
	/// <para>The history goes too, and that is not optional. Removing a
	/// shared or handed-on phone has to mean the messages are gone from
	/// it; leaving them behind for whoever signs in next would make this
	/// button worse than useless. It is what Sign out does when no
	/// fingerprint is set up, and what is left for a phone that is being
	/// handed on when one is.</para>
	/// </summary>
	[RelayCommand]
	private async Task RemovePhoneAsync()
	{
		var page = Application.Current?.Windows.FirstOrDefault()?.Page;
		if (page is null)
		{
			return;
		}

		var locks = _fingerprint.CanLock;
		var confirmed = await page.DisplayAlertAsync(
			locks ? "Remove this phone?" : "Sign out?",
			_screens.Say(
				"This phone will stop receiving messages, and the messages held on it will be deleted."
					+ (locks ? " Fingerprint sign-in is turned off, and you will need to sign in again the usual way." : string.Empty),
				"This phone stops receiving messages, and the messages on it are deleted."
					+ (locks ? " Fingerprint sign-in is turned off too." : string.Empty)),
			locks ? "Remove" : "Sign out",
			"Cancel").ConfigureAwait(true);

		if (!confirmed)
		{
			return;
		}

		Busy = true;

		try
		{
			await _auth.SignOutAsync().ConfigureAwait(true);

			// Reset, not clear. Clearing leaves behind the point it
			// reached so the poll does not fetch it all straight back —
			// which is right for the member who asked for it, and wrong
			// for whoever signs in next: they would inherit a mark set
			// against somebody else's messages and never see their own
			// history, with nothing on screen to say why. Reset keeps the
			// mark against the member who set it, so the same member
			// signing back in still does not get back what they cleared.
			await _owner.ResetAsync().ConfigureAwait(true);

			if (Shell.Current is AppShell shell)
			{
				await shell.RefreshAsync().ConfigureAwait(true);
			}
		}
		finally
		{
			Busy = false;
		}
	}
}
