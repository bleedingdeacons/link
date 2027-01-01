using System.Reflection;
using CommunityToolkit.Maui;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Serilog;
using TheBleedingDeacons.Intergroup.Link.Extensions;
using TheBleedingDeacons.Intergroup.Link.Models;
using TheBleedingDeacons.Intergroup.Link.Services;
using TheBleedingDeacons.Intergroup.Link.Services.Interfaces;
using TheBleedingDeacons.Intergroup.Link.Support;
using TheBleedingDeacons.Intergroup.Link.ViewModels;
using TheBleedingDeacons.Intergroup.Link.Views;
using TheBleedingDeacons.Freedom.Client;
using TheBleedingDeacons.Freedom.Client.Maui;
using TheBleedingDeacons.Inventory;
using TheBleedingDeacons.Inventory.Maui;

namespace TheBleedingDeacons.Intergroup.Link;

public static class MauiProgram
{
	public static MauiApp CreateMauiApp()
	{
#if IOS || MACCATALYST
		// Keep everything SecureStorage writes on the handset that wrote it.
		//
		// MAUI's own default is AfterFirstUnlock, which is included in
		// encrypted device backups and restores onto a different device. For
		// Link that would carry the history key and the session token onto a
		// handset the intergroup never enrolled — the same outcome
		// AndroidManifest.xml's allowBackup="false" comment describes as
		// precisely what the enrolment flow exists to prevent. Principle keeps
		// this phone's own keys the same way. ThisDeviceOnly has identical unlock semantics, which
		// matters because a push can arrive on a locked phone, and excludes
		// the item from migration.
		//
		// Must be set before anything reads or writes SecureStorage. Items
		// already stored keep the attribute they were written with; those
		// follow at the next enrolment.
		SecureStorage.DefaultAccessible = Security.SecAccessible.AfterFirstUnlockThisDeviceOnly;
#endif

		var builder = MauiApp.CreateBuilder();

		// ── Load appsettings.json from the embedded resource ──────────
		// MAUI does not pick appsettings.json up the way ASP.NET Core does.
		// The file is embedded (see the csproj) and has to be loaded by hand
		// so Serilog's ReadFrom.Configuration actually returns something.
		//
		// The Better Stack settings are not in it, and must not be: they
		// come from Fellowship once the handset has signed in. See
		// RemoteLogging.
		//
		// LinkServices reads the same resource with JsonDocument for the
		// Fellowship section, and goes on doing so: it runs in the headless
		// push process where there is no MauiAppBuilder and no
		// IConfiguration to read from.
		var assembly = Assembly.GetExecutingAssembly();
		using (var stream = assembly.GetManifestResourceStream("appsettings.json"))
		{
			if (stream is not null)
			{
				var json = new ConfigurationBuilder()
					.AddJsonStream(stream)
					.Build();
				builder.Configuration.AddConfiguration(json);
			}
			else
			{
				System.Diagnostics.Debug.WriteLine(
					"WARNING: appsettings.json embedded resource not found. Available resources: "
					+ string.Join(", ", assembly.GetManifestResourceNames()));
			}
		}

		builder
			.UseMauiApp<App>()
			.UseMauiCommunityToolkit()
			.ConfigureFonts(fonts =>
			{
				fonts.AddFont("OpenSans-Regular.ttf", "OpenSansRegular");
				fonts.AddFont("OpenSans-Semibold.ttf", "OpenSansSemibold");

				// The starship console's lettering: tall and narrow, under
				// the SIL Open Font License (Resources/Licences). Regular
				// only, because bold here is FontAttributes, which Android
				// draws from the regular face whatever else is registered.
				fonts.AddFont("Antonio-Regular.ttf", "AntonioRegular");

				// The silo terminal's: fixed-width, under the same licence,
				// and regular only for the same reason.
				fonts.AddFont("IBMPlexMono-Regular.ttf", "IBMPlexMonoRegular");
			})
			.ConfigureMauiHandlers(handlers =>
			{
				// Apple's own Sign in with Apple button on iOS, an empty
				// view on Android. See AppleSignInButton.
				handlers.AddHandler<AppleSignInButton, AppleSignInButtonHandler>();
			});

		// ── Logging ───────────────────────────────────────────────────
		// Inventory (bleedingdeacons/inventory), shared with Register: a
		// rolling file, the IDE and logcat in Debug, the console on desktop,
		// every enricher, the crash handlers for unhandled AppDomain,
		// unobserved-task and Android exceptions, ILogger<T> routed through
		// Serilog, and a log shipper that holds on disk until the site says
		// where to ship. See RemoteLogging.
		//
		// It cannot throw: a logger that will not build leaves Serilog's
		// silent default, and every Log.* call downstream becomes a no-op
		// rather than a null reference.
		//
		// App:Name and App:Environment feed the enrichers and the log file
		// name. appsettings.json is git-ignored and CI writes a placeholder,
		// so a build without them is a real possibility.
		var appName = builder.Configuration["App:Name"] ?? "Link";
		builder.UseInventory(new InventoryMauiOptions
		{
			Application = appName,
			Environment = builder.Configuration["App:Environment"] ?? "Development",
#if DEBUG
			DeveloperSinks = true,
#endif
			// adb -s <serial> logcat -s Link:V
			LogcatTag = "Link",
			// Better Stack gets the same introduction Fellowship does. It is
			// not behind the bot protection this was written for, but a log
			// shipper that names itself is worth having in its own right.
			UserAgent = AppUserAgent.Current(),
			Configure = cfg => cfg.ReadFrom.Configuration(builder.Configuration),
			// Email addresses become per-handset tokens before any sink sees
			// them, exception text included. Sign-in is logged in detail, and
			// a password sign-in or a refusal from Fellowship can carry the
			// address the member typed. See EmailRedactor.
			Redact = new EmailRedactor(LogRedactionKey.Get()).Redact,
		});

		if (LogRedactionKey.Fault is { } redactionFault)
		{
			Log.Warning(redactionFault, "The log redaction key could not be kept; addresses are still hidden, but their tokens will not match across launches");
		}

		// Framework is its own property rather than folded into the message
		// so the aggregator can filter on it directly — the quickest way to
		// tell one runtime from another across a fleet.
		Log.Information(
			"Application {AppName} v{Version} (build {Build}, built {Built}) starting on {Platform} under {Framework} and {Maui}; server {Server}",
			appName,
			BuildInfo.Version,
			BuildInfo.Build,
			BuildInfo.BuildTimestamp,
			DeviceInfo.Platform,
			BuildInfo.Framework,
			BuildInfo.Maui,
			LinkServices.Configuration.IsConfigured ? LinkServices.Configuration.BaseUrl : "(not configured)");

#if ANDROID
		_ = SecurityProvider.ReportAsync();
#endif

		// The singletons come from LinkServices rather than being
		// constructed here, and that is the whole point of it: the Android
		// push service runs with no MAUI host and needs the *same* graph.
		// Registering fresh instances in this container would give the app
		// a second JsonMessageHistory over the same file, whose write lock
		// is per-instance.
		builder.Services.AddSingleton(LinkServices.Configuration);
		builder.Services.AddSingleton(LinkServices.Sessions);
		builder.Services.AddSingleton(RemoveRetiredState());
		builder.Services.AddSingleton(LinkServices.Keys);
		builder.Services.AddFellowshipParts(LinkServices.Client, LinkServices.History);
		builder.Services.AddSingleton(LinkServices.Messages);
		builder.Services.AddSingleton(LinkServices.Push);
		// Reads the notification permission for the settings indicator and
		// never asks for it — MainActivity does the asking. Not in
		// LinkServices, because that graph exists for the headless push
		// service and nothing without a screen has any use for this.
		builder.Services.AddSingleton<INotificationPermission, NotificationPermission>();

		// The record of changes to the member's devices, read at each sync and
		// from Settings. Not in LinkServices: the push service only shows the
		// notice, and reading the record is for a screen.
		builder.Services.AddSingleton<IDeviceChangeMark, DeviceChangeMark>();
		builder.Services.AddSingleton<DeviceChanges>();

		// Who has joined and is waiting to be welcomed, likewise read at each sync.
		builder.Services.AddSingleton<IWelcomeMark, WelcomeMark>();
		builder.Services.AddSingleton<Welcomes>();

		builder.Services.AddSingleton<IUiDispatcher, MainThreadDispatcher>();
		builder.Services.AddSingleton<IArrivalSound, ArrivalSound>();
		builder.Services.AddSingleton<IRecipientListing, RecipientListing>();
		builder.Services.AddSingleton<IPullToRefresh, PullToRefresh>();
		builder.Services.AddSingleton<IAppleSignIn, AppleSignIn>();
		builder.Services.AddSingleton<INativeGoogleSignIn, NativeGoogleSignIn>();
		// Fingerprint sign-in. Not in LinkServices either: the push service
		// goes on delivering to a phone signed out behind a finger, and has
		// no screen to guard. See FingerprintSignIn.
		builder.Services.AddSingleton<IFingerprintReader, FingerprintReader>();
		builder.Services.AddSingleton<IFingerprintState, FingerprintState>();
		builder.Services.AddSingleton<FingerprintSignIn>();
		builder.Services.AddSingleton<KeyGeneration>();
		builder.Services.AddSingleton<DeviceAuthService>();
		// Backing up and restoring. Not in LinkServices: the push service has
		// no screen to offer it on. See MessageBackup.
		builder.Services.AddSingleton<IBackupFiles, BackupFiles>();
		builder.Services.AddSingleton<MessageBackup>();

		// Where the log shipper's settings come from. See RemoteLogging.
		// SecureStorage under the key Link has always used, so a handset
		// upgrading keeps what it was told until the site answers again.
		builder.Services.AddSingleton<ILoggingSettingsStore>(new SecureStorageLoggingSettingsStore("link_logging"));

		// The answer comes from Freedom, on the same site as Fellowship, from
		// its `link` application — signed in to with this handset's
		// Fellowship session, so there is no second Google sign-in. Through
		// LinkServices' HttpClient, the platform's own stack, for the same
		// firewall. A build with no site to talk to never has an answer.
		builder.Services.AddSingleton<ILoggingSource>(sp =>
			Uri.TryCreate(LinkServices.Configuration.BaseUrl, UriKind.Absolute, out var site) && LinkServices.Configuration.IsConfigured
				? new FreedomLoggingSource(new FreedomClientSession(new FreedomClient(
					new FreedomOptions { BaseUrl = site, Application = "link" },
					new SecureStorageFreedomStore("link"),
					new SecureStorageCredentialStore("link"),
					device: new LinkDeviceIdentity(),
					httpClient: LinkServices.Http,
					logger: sp.GetService<ILogger<FreedomClient>>())),
					new HandoverRecord(),
					static (session, cancellationToken) => LinkServices.Client.SessionProofAsync(session.Token, cancellationToken))
				: NoLoggingSource.Instance);
		builder.Services.AddSingleton<RemoteLogging>();

		// One instance, as the concrete type for App to apply at startup and
		// as the interface for Settings to change.
		builder.Services.AddSingleton<ThemeChoice>();
		builder.Services.AddSingleton<IThemeChoice>(sp => sp.GetRequiredService<ThemeChoice>());
		builder.Services.AddSingleton<CompactScreens>();
		builder.Services.AddSingleton<ICompactScreens>(sp => sp.GetRequiredService<CompactScreens>());

		builder.Services.AddSingleton<SignInViewModel>();
		builder.Services.AddSingleton<MessagesViewModel>();
		// Transient, unlike the others: one instance per conversation
		// opened. A singleton would keep the previous conversation on
		// screen for the instant before the next one loads, which reads as
		// the wrong one having opened.
		builder.Services.AddTransient<ConversationViewModel>();
		// Transient as well, and it was a singleton until conversations.
		// A singleton kept the last draft's reply pointer, so a new message
		// written after a reply went out answering it — harmless while the
		// list was flat, and filed under the wrong conversation once it was
		// not. A forward has to answer nothing, and a fresh Compose is the
		// only way to be sure it does.
		builder.Services.AddTransient<ComposeViewModel>();
		builder.Services.AddSingleton<SettingsViewModel>();
		builder.Services.AddTransient<DeviceHistoryViewModel>();
		builder.Services.AddSingleton<UnlockViewModel>();

		builder.Services.AddSingleton<SignInPage>();
		builder.Services.AddSingleton<MessagesPage>();
		builder.Services.AddSingleton<UnlockPage>();
		// Transient for the same reason its view model is.
		builder.Services.AddTransient<ConversationPage>();
		builder.Services.AddTransient<ComposePage>();
		// Transient now that it is pushed rather than a tab, like Compose:
		// a page instance can sit in the navigation stack only once, and a
		// singleton would be the same object pushed on every visit. Its
		// view model stays a singleton, so nothing on it is lost.
		builder.Services.AddTransient<SettingsPage>();
		builder.Services.AddTransient<DeviceHistoryPage>();

#if DEBUG
		builder.Logging.AddDebug();
#endif

		var app = builder.Build();

		// ── Tell the log shipper where to ship ────────────────────────
		// UseInventory started it holding, because nothing could be read
		// before the container existed. Now it can: whatever the site last
		// handed this handset. Nothing stored — a fresh install, or a
		// handset that has signed out — goes on holding until the site
		// answers; AppShell asks it once the shell is up.
		//
		// Resolved here, not left to the first caller, for the push process
		// too: it has no shell, and the sign-out message RemoteLogging
		// listens for can come from its sync.
		//
		// Blocking on SecureStorage, as LinkServices does for the history
		// key, and for the same reason. It must not stop the app starting.
		try
		{
			app.Services.GetRequiredService<RemoteLogging>().ApplyStoredAsync().GetAwaiter().GetResult();
		}
#pragma warning disable CA1031 // Deliberately broad: logging must not stop a launch.
		catch (Exception ex)
#pragma warning restore CA1031
		{
			Log.Warning(ex, "Stored log settings could not be applied; logging locally only");
		}

		return app;
	}

	/// <summary>
	/// Remove what this phone kept before Link's update. Here, so that it is gone before
	/// the app asks whether anybody is signed in.
	/// </summary>
	private static RetiredState RemoveRetiredState()
	{
		var retired = new RetiredState(
			FileSystem.AppDataDirectory,
			SecureStorage.GetAsync,
			static name => SecureStorage.Remove(name));

		retired.RemoveAsync().GetAwaiter().GetResult();

		return retired;
	}
}
