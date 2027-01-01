using Android.App;
using Android.Runtime;

namespace TheBleedingDeacons.Intergroup.Link;

#if LINK_UITESTS || LINK_LOCAL
// The UI tests' stand-in and the local site are plain HTTP, and on this PC.
[Application(UsesCleartextTraffic = true)]
#else
[Application]
#endif
public sealed class MainApplication : MauiApplication
{
	public MainApplication(IntPtr handle, JniHandleOwnership ownership)
		: base(handle, ownership)
	{
	}

	public override void OnCreate()
	{
		// First, because MAUI starts making requests from inside base.OnCreate, and
		// this also runs when a push starts the process with no screen.
		SecurityProvider.Start(this);

		base.OnCreate();
	}

	protected override MauiApp CreateMauiApp() => MauiProgram.CreateMauiApp();
}
