using TheBleedingDeacons.Intergroup.Link.Support;
using TheBleedingDeacons.Intergroup.Link.UiTests.Driver;

namespace TheBleedingDeacons.Intergroup.Link.UiTests.Support;

/// <summary>
/// One UI test: a stand-in for the intergroup and Firebase, and the app on the
/// phone as if newly installed. Tests share a phone, so they never run side
/// by side.
/// </summary>
[Collection(nameof(OnePhoneCollection))]
[Trait("Category", "UI")]
public abstract class UiTest : IDisposable
{
	/// <summary>Names the device to take over. Without it every UI test is skipped.</summary>
	public const string SerialVariable = "LINK_UITEST_SERIAL";

	private static readonly string Port = $"tcp:{UiTestSettings.Port}";

	private readonly Adb _adb;

	protected UiTest()
	{
		var serial = Environment.GetEnvironmentVariable(SerialVariable);
		Assert.SkipWhen(string.IsNullOrWhiteSpace(serial), $"Needs an Android device: set {SerialVariable}, or run Utils/ui-tests.ps1.");

		_adb = new Adb(serial!);
		if (!_adb.Shell("pm", "list", "packages", UiTestSettings.Package).Contains(UiTestSettings.Package, StringComparison.Ordinal))
		{
			throw new InvalidOperationException($"{UiTestSettings.Package} is not on {serial}. Utils/ui-tests.ps1 builds and installs it.");
		}

		StandIn = new StandIn();
		_adb.Run("reverse", Port, Port);
		Phone = new Phone(_adb);
	}

	protected Phone Phone { get; }

	protected StandIn StandIn { get; }

	public void Dispose()
	{
		StandIn.Dispose();
		GC.SuppressFinalize(this);
		if (StandIn.Failure is { } failure)
		{
			throw new InvalidOperationException("The stand-in failed, so this test says nothing about the app.", failure);
		}
	}

	// ── What nearly every test does first ─────────────────────────────

	/// <summary>A new phone, signed in with a password, at the message list.</summary>
	protected void SignIn()
	{
		Phone.StartFresh();
		TypePassword(StandIn.Password);
		Phone.See("MessagesPage");
	}

	/// <summary>Fill in the sign-in page and send it.</summary>
	protected void TypePassword(string password)
	{
		Phone.Type("SignInEmail", StandIn.Email);
		Phone.Type("SignInPassword", password);
		Phone.ScrollAndTap("SignInSubmit");
	}

	/// <summary>
	/// Leave the message list and come back to it, which is when Link asks for
	/// what is new: this build gets no pushes, and pulling is off until it is
	/// switched on in Settings.
	/// </summary>
	protected void CheckForNew()
	{
		Phone.Tap("MessagesCompose");
		Phone.See("ComposePage");
		Phone.Back();
		Phone.See("MessagesPage");
	}

	/// <summary>Have a message arrive, and wait for it in the list. Answers its id.</summary>
	protected long Receive(Fellow from, string subject, string body)
	{
		var id = StandIn.Deliver(from, subject, body);
		CheckForNew();
		Phone.SeeText("MessagesSubject", subject);
		return id;
	}

	/// <summary>From the message list to a conversation.</summary>
	protected void OpenConversation(string subject)
	{
		Phone.TapText(subject);
		Phone.See("ConversationPage");
	}

	/// <summary>The same, where the row's words are more than the subject.</summary>
	protected void OpenConversation(string subject, string rowId)
	{
		Phone.SeeText(rowId, subject);
		Phone.Tap(rowId);
		Phone.See("ConversationPage");
	}

	/// <summary>From the message list to Settings.</summary>
	protected void OpenSettings()
	{
		Phone.Tap("MessagesMore");
		Phone.Tap("MessagesMenuSettings");
		Phone.See("SettingsPage");
	}

	/// <summary>From here on, nothing the phone asks for can be reached.</summary>
	protected void LoseSignal() => _adb.Run("reverse", "--remove", Port);

	/// <summary>On the compose page, find somebody and choose them.</summary>
	protected void Address(Fellow fellow)
	{
		Phone.TypeOnly("ComposeSearch", fellow.Name);
		Phone.Tap("ComposeCandidateName");
		Phone.SeeText("ComposeChosenName", fellow.Name);
	}

	/// <summary>Wait for the stand-in to have something the phone sends without showing it.</summary>
	protected static void Eventually(string what, Func<bool> happened)
	{
		if (!SpinWait.SpinUntil(happened, TimeSpan.FromSeconds(15)))
		{
			throw new TimeoutException($"Waited 15 seconds for {what}.");
		}
	}
}

/// <summary>Keeps the UI tests off each other's phone, and off each other's port.</summary>
[CollectionDefinition(nameof(OnePhoneCollection), DisableParallelization = true)]
public sealed class OnePhoneCollection;
