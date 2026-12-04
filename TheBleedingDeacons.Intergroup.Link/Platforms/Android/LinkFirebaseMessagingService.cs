using Android.App;
using Android.Content;
using Android.OS;
using AndroidX.Core.App;
using CommunityToolkit.Mvvm.Messaging;
using Firebase.Messaging;
using Serilog;
using TheBleedingDeacons.Intergroup.Link.Models;
using TheBleedingDeacons.Intergroup.Link.Services.Interfaces;
using AndroidApp = Android.App.Application;

namespace TheBleedingDeacons.Intergroup.Link.Platforms.Android;

/// <summary>
/// Receives Fellowship's push messages.
///
/// <para>This runs with no UI and possibly with no app: Android starts
/// the service to deliver a message even when Link has been swiped away.
/// That is precisely why Fellowship sends <b>data-only</b> messages. A
/// message carrying a <c>notification</c> block would be rendered by the
/// system tray before this code ever ran — which would mean the subject
/// and body travelling through Google in the clear and landing on a lock
/// screen. Everything arrives sealed, this service opens it, and the app
/// decides what the tray says.</para>
///
/// <para><b>What the tray says is deliberately thin.</b> The sender's
/// name and "New message". Not the subject, and never the body. A
/// notification is read by whoever is standing near the phone, and the
/// point of encrypting the payload would be lost if the app then printed
/// it on the lock screen. Someone who wants to read it opens the app.
/// </para>
///
/// <para>The one thing that defeats this entirely is the app being
/// force-stopped, by the user or by an OEM battery manager: a stopped app
/// receives nothing until it is opened again. That is survivable here in
/// a way it is not for Hand — a message is not an alarm — because the
/// next poll collects everything that was missed.</para>
/// </summary>
[Service(Exported = false)]
[IntentFilter(["com.google.firebase.MESSAGING_EVENT"])]
public sealed class LinkFirebaseMessagingService : FirebaseMessagingService
{
	/// <summary>
	/// The one notification channel. Created here rather than at startup
	/// because this service can run before the app has ever been opened
	/// in this process.
	/// </summary>
	public const string ChannelId = "link_messages";

	/// <summary>
	/// The channel for notices that the member's devices changed. Its own, so a
	/// member who turns message sounds off still hears that a phone was added,
	/// and so its importance can be chosen apart from the messages'.
	/// </summary>
	public const string AccountChannelId = "link_account";

	/// <summary>
	/// How long delivery may take before it is abandoned.
	///
	/// <para>Firebase allows roughly twenty seconds for a high-priority
	/// message before it stops waiting and may kill the process. Ten
	/// leaves room to give up tidily inside that budget. Nothing on this
	/// path makes a network call — the message arrived in the payload —
	/// so ten seconds is an enormous margin over what it takes.</para>
	/// </summary>
	private static readonly TimeSpan DeliveryBudget = TimeSpan.FromSeconds(10);

	public override void OnMessageReceived(RemoteMessage message)
	{
		ArgumentNullException.ThrowIfNull(message);

		base.OnMessageReceived(message);

		try
		{
			var data = message.Data;
			if (data is null || data.Count == 0)
			{
				return;
			}

			var fields = new Dictionary<string, string>(data, StringComparer.Ordinal);

			// Somebody joined Link. It carries their member id and nothing else;
			// see JoinNotice. The message list shows the card to welcome them.
			if (JoinNotice.FromPush(fields) is { } joined)
			{
				// Not signed in: a stale push token at the server. Nobody to tell.
				if (HeadlessMessages.Resolve() is not null)
				{
					NotifyJoined(joined, HeadlessMessages.NameOf(joined.MemberId));
					WeakReferenceMessenger.Default.Send(new FellowJoined(joined));
				}

				return;
			}

			// A notice that the member's devices changed. It carries no message,
			// only that something happened; see DeviceNotice.
			if (DeviceNotice.FromPush(fields) is { } notice)
			{
				// Not signed in: a stale push token at the server. Nothing to warn.
				if (HeadlessMessages.Resolve() is not null)
				{
					NotifyDeviceChange(notice);
					WeakReferenceMessenger.Default.Send(new DeviceChangeReported(notice));
				}

				return;
			}

			if (!data.TryGetValue("k", out var wrappedKey) || !data.TryGetValue("p", out var payload))
			{
				// Not one of ours, or a Fellowship older than this build.
				// Ignored rather than reported: the poll will collect
				// whatever it was.
				return;
			}

			// Resolved on the delivery path rather than cached in a field:
			// this service is created and destroyed by Android at will, so
			// there is no instance lifetime to cache against, and a
			// service resolved once would be one this handset kept using
			// after signing out.
			//
			// Blocking is deliberate. OnMessageReceived has no async form,
			// and returning before the notification is posted is how a
			// message silently never arrives.
			var service = HeadlessMessages.Resolve();
			if (service is null)
			{
				return;
			}

			data.TryGetValue("id", out var id);
			data.TryGetValue("s", out var sender);

			var stored = service.ReceivePushAsync(SealedMessage.FromPush(wrappedKey, payload, id, sender))
				.WaitAsync(DeliveryBudget)
				.GetAwaiter()
				.GetResult();

			if (stored is null)
			{
				// The envelope would not open — almost always a keypair
				// this handset has lost. Nothing is shown, because "New
				// message" for something the app cannot display is worse
				// than silence. The next sync reports the key fault, with a
				// session token to hand.
				return;
			}

			Notify(stored);
		}
		catch (TimeoutException ex)
		{
			// Past the budget. The message is on the server and the next
			// poll will fetch it.
			Log.Warning(ex, "A pushed message took longer than {Budget} to deliver; leaving it for the poll", DeliveryBudget);
		}
#pragma warning disable CA1031 // Deliberately broad: see below.
		catch (Exception ex)
#pragma warning restore CA1031
		{
			// Still swallowed, and for the unchanged reason: throwing out
			// of OnMessageReceived kills the process Android started to
			// deliver this message, and the message is already safe on the
			// server — the next poll fetches it.
			//
			// What has changed is that it is no longer swallowed *without
			// trace*. The original comment said there was nowhere to report
			// to that was not itself a thing that can throw, and that was
			// true when it was written; the pipeline UseInventory builds
			// cannot throw back at us, so writing here does not reintroduce
			// the hazard it was guarding against.
			Log.Error(ex, "A pushed message could not be delivered; the poll will collect it");
		}
	}

	/// <summary>
	/// Firebase has issued this handset a new registration token.
	///
	/// <para>Tokens rotate on their own — a restored backup, a cleared app
	/// data, Google's own schedule — and a server pushing to the old one
	/// gets no error worth acting on. So the handset tells Fellowship
	/// rather than waiting to be asked, and until it does, polling covers
	/// the gap.</para>
	/// </summary>
#pragma warning disable S1133 // Deprecated upstream with no replacement in this binding; see the remarks.
	[Obsolete("Overrides a deprecated Firebase callback; see the remarks.")]
#pragma warning restore S1133
	public override void OnNewToken(string token)
	{
		ArgumentNullException.ThrowIfNull(token);

		// Deprecated upstream with no replacement in this binding.
		// Overriding it is the only way to hear about a rotation promptly;
		// the backstop is that DeviceAuthService sends the current token
		// at every enrolment *and at every launch*, and the poll covers
		// the gap either way. The launch half matters more than it looks:
		// this callback fires on rotation, so a handset whose token was
		// simply not ready at enrolment never heard from it at all.
#pragma warning disable CS0618
		base.OnNewToken(token);
#pragma warning restore CS0618

		try
		{
			HeadlessMessages.ReportPushToken(token).WaitAsync(DeliveryBudget).GetAwaiter().GetResult();
		}
#pragma warning disable CA1031 // Deliberately broad: see below.
		catch (Exception ex)
#pragma warning restore CA1031
		{
			// Swallowed for the same reason as above, and now recorded for
			// the same reason too. A token that did not reach Fellowship
			// means pushes go to the old one and stop arriving; polling
			// covers it, and the next launch retries it — which is what
			// App.OnStart is for.
			Log.Error(ex, "A rotated push token could not be registered; this handset will poll until the next launch");
		}
	}

	/// <summary>
	/// Put the sender's name in the tray, and nothing else.
	/// </summary>
	private static void Notify(LinkMessage message)
	{
		var context = AndroidApp.Context;

		var packageName = context.PackageName;
		if (packageName is null)
		{
			return;
		}

		EnsureChannel();

		var intent = context.PackageManager?.GetLaunchIntentForPackage(packageName);
		intent?.SetFlags(ActivityFlags.SingleTop | ActivityFlags.ClearTop);

		var pending = intent is null
			? null
			: PendingIntent.GetActivity(
				context,
				0,
				intent,
				PendingIntentFlags.UpdateCurrent | PendingIntentFlags.Immutable);

		// What a lock screen set to hide sensitive content shows instead.
		// Both versions say the same thing, because there is nothing in
		// either one worth hiding — the point of sealing the payload would
		// be lost if the app then printed it in the tray.
		var publicVersion = new NotificationCompat.Builder(context, ChannelId);
		publicVersion.SetContentTitle("Link");
		publicVersion.SetContentText("New message");
		publicVersion.SetSmallIcon(global::Android.Resource.Drawable.SymActionEmail);

		// Written as statements rather than a fluent chain: each call is
		// declared to return a nullable builder, so chaining them makes the
		// analyser right to complain and makes the code wrong to read.
		var builder = new NotificationCompat.Builder(context, ChannelId);
		builder.SetContentTitle(string.IsNullOrEmpty(message.Sender) ? "New message" : message.Sender);
		builder.SetContentText("New message");
		builder.SetSmallIcon(global::Android.Resource.Drawable.SymActionEmail);
		builder.SetAutoCancel(true);
		builder.SetVisibility((int)NotificationVisibility.Private);
		builder.SetPublicVersion(publicVersion.Build());

		if (pending is not null)
		{
			builder.SetContentIntent(pending);
		}

		var notification = builder.Build();
		if (notification is null)
		{
			return;
		}

		// Keyed on the message id, so the same message arriving twice —
		// pushed, then polled — replaces its own notification rather than
		// stacking a second one.
		var manager = NotificationManagerCompat.From(context);
		if (manager is null)
		{
			return;
		}

		manager.Notify((int)(message.Id % int.MaxValue), notification);
	}

	/// <summary>
	/// Tell the member a phone was added, re-keyed or taken over.
	///
	/// <para>The words are safe on a lock screen: they name nobody and say only
	/// what happened to this account. Tapping it opens Link, whose message list
	/// shows the warning with the date and the way to answer it.</para>
	/// </summary>
	private static void NotifyDeviceChange(DeviceNotice notice)
	{
		var context = AndroidApp.Context;

		var packageName = context.PackageName;
		if (packageName is null)
		{
			return;
		}

		EnsureAccountChannel();

		var intent = context.PackageManager?.GetLaunchIntentForPackage(packageName);
		intent?.SetFlags(ActivityFlags.SingleTop | ActivityFlags.ClearTop);

		var pending = intent is null
			? null
			: PendingIntent.GetActivity(
				context,
				0,
				intent,
				PendingIntentFlags.UpdateCurrent | PendingIntentFlags.Immutable);

		var builder = new NotificationCompat.Builder(context, AccountChannelId);
		builder.SetContentTitle("Link");
		builder.SetContentText(notice.Text);
		builder.SetStyle(new NotificationCompat.BigTextStyle().BigText(notice.Text));
		builder.SetSmallIcon(global::Android.Resource.Drawable.IcDialogAlert);
		builder.SetAutoCancel(true);
		builder.SetVisibility((int)NotificationVisibility.Public);

		if (pending is not null)
		{
			builder.SetContentIntent(pending);
		}

		var notification = builder.Build();
		if (notification is null)
		{
			return;
		}

		// Keyed on the entry, so a notice pushed twice replaces itself.
		NotificationManagerCompat.From(context)?.Notify(notice.NotificationId, notification);
	}

	/// <summary>
	/// Tell the member somebody joined, by name when this phone already knows it.
	///
	/// <para>On the messages channel: it is fellowship news, not account security. A
	/// lock screen set to hide sensitive content shows only that somebody joined, as
	/// a message there shows only "New message". Tapping it opens Link, whose message
	/// list has the card to welcome them.</para>
	/// </summary>
	private static void NotifyJoined(JoinNotice notice, string? name)
	{
		var context = AndroidApp.Context;

		var packageName = context.PackageName;
		if (packageName is null)
		{
			return;
		}

		EnsureChannel();

		var intent = context.PackageManager?.GetLaunchIntentForPackage(packageName);
		intent?.SetFlags(ActivityFlags.SingleTop | ActivityFlags.ClearTop);

		var pending = intent is null
			? null
			: PendingIntent.GetActivity(
				context,
				0,
				intent,
				PendingIntentFlags.UpdateCurrent | PendingIntentFlags.Immutable);

		var publicVersion = new NotificationCompat.Builder(context, ChannelId);
		publicVersion.SetContentTitle("Link");
		publicVersion.SetContentText(JoinNotice.Text(null));
		publicVersion.SetSmallIcon(global::Android.Resource.Drawable.SymActionEmail);

		var text = JoinNotice.Text(name);

		var builder = new NotificationCompat.Builder(context, ChannelId);
		builder.SetContentTitle("Link");
		builder.SetContentText(text);
		builder.SetStyle(new NotificationCompat.BigTextStyle().BigText(text));
		builder.SetSmallIcon(global::Android.Resource.Drawable.SymActionEmail);
		builder.SetAutoCancel(true);
		builder.SetVisibility((int)NotificationVisibility.Private);
		builder.SetPublicVersion(publicVersion.Build());

		if (pending is not null)
		{
			builder.SetContentIntent(pending);
		}

		var notification = builder.Build();
		if (notification is null)
		{
			return;
		}

		// Keyed on the member, so a notice pushed twice replaces itself.
		NotificationManagerCompat.From(context)?.Notify(notice.NotificationId, notification);
	}

	/// <summary>The account channel, made once; see <see cref="EnsureChannel"/> on why it can't change.</summary>
	private static void EnsureAccountChannel()
	{
		if (!OperatingSystem.IsAndroidVersionAtLeast(26))
		{
			return;
		}

		var manager = (NotificationManager?)AndroidApp.Context.GetSystemService(Context.NotificationService);

		if (manager?.GetNotificationChannel(AccountChannelId) is not null)
		{
			return;
		}

		// Default importance, as messages: it makes a sound and sits in the tray.
		var channel = new NotificationChannel(AccountChannelId, "Account security", NotificationImportance.Default)
		{
			Description = "When a phone is added to your account, or one is given a new key",
		};

		manager?.CreateNotificationChannel(channel);
	}

	/// <summary>
	/// Create the channel if it is not there.
	///
	/// <para>A channel's importance and sound are fixed when it is created
	/// and cannot be changed afterwards — Hand learned that the expensive
	/// way. Changing either of these later means a new channel id, not an
	/// edit to this one.</para>
	/// </summary>
	private static void EnsureChannel()
	{
		if (!OperatingSystem.IsAndroidVersionAtLeast(26))
		{
			return;
		}

		var context = AndroidApp.Context;
		var manager = (NotificationManager?)context.GetSystemService(Context.NotificationService);

		if (manager?.GetNotificationChannel(ChannelId) is not null)
		{
			return;
		}

		// Default importance: a message makes a sound and appears in the
		// tray. It does not take the screen over — that is Hand's job for
		// a helpline alert, and doing it for ordinary fellowship business
		// would train people to dismiss both.
		var channel = new NotificationChannel(ChannelId, "Messages", NotificationImportance.Default)
		{
			Description = "Messages from your intergroup",
		};

		manager?.CreateNotificationChannel(channel);
	}
}
