using System.Diagnostics;
using System.Globalization;
using TheBleedingDeacons.Intergroup.Link.Support;

namespace TheBleedingDeacons.Intergroup.Link.UiTests.Driver;

/// <summary>
/// The phone a test drives: what a member does with their hands and eyes, and
/// nothing they could not. Every wait is for something to appear on the
/// screen, never for a length of time.
/// </summary>
public sealed class Phone(Adb adb)
{
	private const string App = UiTestSettings.Package;

	/// <summary>The first version whose notifications have to be allowed.</summary>
	private const int AsksToNotify = 33;

	private static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);

	/// <summary>The phone's Android, as an API level: 30 is Android 11.</summary>
	public int ApiLevel { get; } = int.Parse(adb.Shell("getprop", "ro.build.version.sdk").Trim(), CultureInfo.InvariantCulture);

	// ── The app ───────────────────────────────────────────────────────

	/// <summary>Wipe the UI-test app and open it, as on a new phone. No other app is touched.</summary>
	public void StartFresh()
	{
		adb.Shell("pm", "clear", App);
		if (ApiLevel >= AsksToNotify)
		{
			adb.Shell("pm", "grant", App, "android.permission.POST_NOTIFICATIONS");
		}

		Open();
		See("SignInPage");
	}

	/// <summary>Stop the app dead and open it again, as after a flat battery.</summary>
	public void Restart()
	{
		adb.Shell("am", "force-stop", App);
		Open();
	}

	/// <summary>What the app has logged since it was last opened.</summary>
	public string Log()
	{
		var process = adb.Shell("pidof", App).Trim();
		return adb.Run("logcat", "-d", $"--pid={process}");
	}

	private void Open()
	{
		adb.Shell("input", "keyevent", "KEYCODE_WAKEUP");
		if (adb.Shell("dumpsys", "window").Contains("mDreamingLockscreen=true", StringComparison.Ordinal))
		{
			throw new InvalidOperationException($"{adb.Serial} is locked. Unlock it, then run the UI tests again.");
		}

		var activity = adb.Shell("cmd", "package", "resolve-activity", "--brief", App)
			.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)[^1];
		adb.Shell("am", "start", "-W", "-n", activity);
	}

	// ── Looking ───────────────────────────────────────────────────────

	public ScreenDump Look()
	{
		var clock = Stopwatch.StartNew();
		string output;
		do
		{
			output = adb.Try("exec-out", "uiautomator", "dump", "/dev/tty").Output;
			if (ScreenDump.Parse(output) is { } screen)
			{
				return screen;
			}
		}
		while (clock.Elapsed < Patience);

		throw new TimeoutException($"The screen never settled enough to read. UI Automator said: {output.Trim()}");
	}

	/// <summary>Wait until the screen gives an answer, and return it.</summary>
	public T Wait<T>(string what, Func<ScreenDump, T?> answer)
		where T : class
	{
		var clock = Stopwatch.StartNew();
		ScreenDump screen;
		do
		{
			screen = Look();
			if (answer(screen) is { } found)
			{
				return found;
			}
		}
		while (clock.Elapsed < Patience);

		throw new TimeoutException($"Waited {Patience.TotalSeconds:0} seconds for {what}. On the screen:{Environment.NewLine}{screen.Describe()}");
	}

	public ScreenNode See(string id) => Wait($"\"{id}\"", s => s.Find(id));

	public void SeeText(string part) => Wait($"the text \"{part}\"", s => s.HasText(part) ? s : null);

	/// <summary>The text of a control, once it contains what it should.</summary>
	public string SeeText(string id, string part) => Saying(id, part).Text;

	/// <summary>
	/// Wait for a page, then for something to be missing from it. The page is
	/// what makes it an answer: anything is missing from a screen that has not
	/// loaded yet.
	/// </summary>
	public void SeeNo(string onPage, string id) =>
		Wait($"\"{onPage}\" without \"{id}\"", s => s.Find(onPage) is not null && s.Find(id) is null ? s : null);

	public void SeeEnabled(string id, bool enabled) =>
		Wait($"\"{id}\" to be {(enabled ? "enabled" : "disabled")}", s => s.ById(id).FirstOrDefault(n => n.Enabled == enabled));

	// ── Touching ──────────────────────────────────────────────────────

	public void Tap(string id) =>
		Press(Wait($"\"{id}\", enabled", s => s.ById(id).FirstOrDefault(n => n.Enabled)));

	/// <summary>Tap something by its words: a list entry, or a button on an Android dialog.</summary>
	public void TapText(string text) => Press(Words(text));

	/// <summary>Tap whichever control with this id contains some words: one row of a list.</summary>
	public void TapText(string id, string part) => Press(Saying(id, part));

	public void TapTwice(string id)
	{
		var node = See(id);
		var tap = $"input tap {Pixels(node.CentreX)} {Pixels(node.CentreY)}";

		// Each takes half a second to start, too long between the taps of a double
		// tap, so the second is started just after the first and not when it is done.
		adb.Shell($"{tap} & sleep 0.15; {tap}; wait");
	}

	/// <summary>Hold a finger on whichever control with this id contains some words, for longer than a long press takes.</summary>
	public void HoldText(string id, string part)
	{
		var node = Saying(id, part);
		var (x, y) = (Pixels(node.CentreX), Pixels(node.CentreY));
		adb.Shell("input", "swipe", x, y, x, y, "1500");
	}

	/// <summary>Pull a list down from its top, to ask for what is new.</summary>
	public void Pull(string id)
	{
		var list = See(id);
		var step = (list.Bottom - list.Top) / 4;
		Swipe(list.CentreX, list.Top + (step / 2), list.Top + (step * 3));
	}

	/// <summary>Scroll down until a control is in sight, wherever it is on the page.</summary>
	public ScreenNode ScrollTo(string id) => ScrollUntil($"\"{id}\"", s => s.Find(id));

	/// <summary>Scroll to a control, and tap it.</summary>
	public void ScrollAndTap(string id)
	{
		ScrollTo(id);
		Tap(id);
	}

	/// <summary>Type into a box, replacing what was there, and put the keyboard away.</summary>
	public void Type(string id, string text)
	{
		TypeOnly(id, text);
		HideKeyboard();

		// A password is dots, and not always as many as were typed.
		if (text.Length > 0 && !Box(id).Password)
		{
			Wait($"\"{id}\" to hold \"{text}\"", s => s.Find(id)?.Box is { } box && box.Text.Contains(text, StringComparison.Ordinal) ? box : null);
		}
	}

	/// <summary>Type into a box and leave the keyboard up, for a list that is there only while the box is in use.</summary>
	public void TypeOnly(string id, string text)
	{
		ScrollTo(id);
		var box = Box(id);
		Press(box);

		if (box.Text.Length > 0)
		{
			adb.Shell("input", "keyevent", "KEYCODE_MOVE_END");
			adb.Shell(["input", "keyevent", .. Enumerable.Repeat("KEYCODE_DEL", box.Text.Length)]);
		}

		if (text.Length > 0)
		{
			adb.Shell("input", "text", Quote(text));
		}
	}

	/// <summary>Set a switch, and check that it moved.</summary>
	public void Set(string id, bool on)
	{
		if (ScrollTo(id).Checked != on)
		{
			Tap(id);
		}

		SeeSet(id, on);
	}

	public void SeeSet(string id, bool on)
	{
		ScrollTo(id);
		Wait($"\"{id}\" to be {(on ? "on" : "off")}", s => s.ById(id).FirstOrDefault(n => n.Checked == on));
	}

	/// <summary>Android's own back.</summary>
	public void Back() => adb.Shell("input", "keyevent", "KEYCODE_BACK");

	private ScreenNode Saying(string id, string part) =>
		Wait($"\"{id}\" to say \"{part}\"", s => s.ById(id).FirstOrDefault(n => n.Text.Contains(part, StringComparison.Ordinal)));

	private ScreenNode Words(string text) =>
		Wait($"\"{text}\"", s => s.Nodes.FirstOrDefault(n => n.Enabled && string.Equals(n.Text, text, StringComparison.OrdinalIgnoreCase)));

	private ScreenNode Box(string id) => Wait($"the box \"{id}\"", s => s.Find(id)?.Box);

	private ScreenNode ScrollUntil(string what, Func<ScreenDump, ScreenNode?> find)
	{
		string? previous = null;
		for (var clock = Stopwatch.StartNew(); ;)
		{
			var screen = Look();
			if (find(screen) is { } node)
			{
				return node;
			}

			// Unchanged after a swipe is the bottom, unless it was still loading.
			var now = screen.Describe();
			if (now == previous && clock.Elapsed > Patience)
			{
				throw new TimeoutException($"Scrolled to the end without finding {what}. On the screen:{Environment.NewLine}{now}");
			}

			previous = now;

			if (screen.Nodes.Where(n => n.Scrollable).MaxBy(n => (n.Right - n.Left) * (n.Bottom - n.Top)) is { } list)
			{
				var step = (list.Bottom - list.Top) / 4;
				Swipe(list.CentreX, list.CentreY + step, list.CentreY - step);
			}
		}
	}

	private void Press(ScreenNode node) =>
		adb.Shell("input", "tap", Pixels(node.CentreX), Pixels(node.CentreY));

	private void Swipe(int x, int fromY, int toY) =>
		adb.Shell("input", "swipe", Pixels(x), Pixels(fromY), Pixels(x), Pixels(toY), "400");

	/// <summary>
	/// Put the keyboard away. Android counts it as shown from when it is asked
	/// for, and a Back pressed before its window is up leaves the page instead.
	/// </summary>
	private void HideKeyboard()
	{
		for (var clock = Stopwatch.StartNew(); adb.Shell("dumpsys", "input_method").Contains("mInputShown=true", StringComparison.Ordinal);)
		{
			if (adb.Shell("dumpsys", "window", "InputMethod").Contains("isVisible=true", StringComparison.Ordinal))
			{
				Back();
				return;
			}

			if (clock.Elapsed > Patience)
			{
				throw new TimeoutException("Android said the keyboard was up, but its window never appeared.");
			}
		}
	}

	/// <summary>For <c>input text</c>: %s is its space, and the device's own shell reads the quotes.</summary>
	internal static string Quote(string text)
	{
		if (text.Any(c => c is '\'' or '%' or < ' ' or > '~'))
		{
			throw new ArgumentException($"adb cannot type \"{text}\": plain ASCII only, without ' or %.", nameof(text));
		}

		return $"'{text.Replace(" ", "%s", StringComparison.Ordinal)}'";
	}

	private static string Pixels(int value) => value.ToString(CultureInfo.InvariantCulture);
}
