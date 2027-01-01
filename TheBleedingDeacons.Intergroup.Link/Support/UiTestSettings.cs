#if LINK_UITESTS
namespace TheBleedingDeacons.Intergroup.Link.Support;

/// <summary>
/// What a UI-test build runs on: a made-up site and key, answered by the
/// stand-in the UI tests run on the PC. Compiled only with
/// <c>-p:LinkUiTests=true</c>, and linked into Link.UiTests so the app and the
/// tests cannot disagree about a port or an address.
/// </summary>
public static class UiTestSettings
{
	/// <summary>The app id of a UI-test build. Never Link's own.</summary>
	public const string Package = "org.thebleedingdeacons.intergroup.link.uitests";

	/// <summary>The stand-in's port: the PC's, and the phone's through <c>adb reverse</c>.</summary>
	public const int Port = 18191;

	/// <summary>
	/// The intergroup's site. Nobody can own this name, and no request reaches
	/// it: see <see cref="StandInUri"/>. It is https because Link accepts nothing else.
	/// </summary>
#pragma warning disable S1075 // Made up, and meant to be the same everywhere.
	public const string BaseUrl = "https://intergroup.example";
#pragma warning restore S1075

	public const string ApiKey = "ui-tests-only";

	/// <summary>
	/// Where a request goes instead: the phone's own loopback, with the host it
	/// was meant for as the first part of the path.
	/// </summary>
	public static Uri StandInUri(Uri meant)
	{
		ArgumentNullException.ThrowIfNull(meant);
		return new Uri($"http://127.0.0.1:{Port}/{meant.Host}{meant.PathAndQuery}");
	}
}
#endif
