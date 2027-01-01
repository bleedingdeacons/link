using Android.Content;
using Android.Gms.Common;
using Android.Gms.Security;
using Java.Security;
using Javax.Net.Ssl;
using Serilog;

namespace TheBleedingDeacons.Intergroup.Link;

/// <summary>
/// Gives Android 7 to 11 the TLS code Google Play Services keeps up to date, in place of
/// the phone's own.
///
/// <para><b>Why.</b> A connection recorded today can be opened later by a quantum
/// computer unless its key exchange is post-quantum. Google brings that to Android 12 and
/// up through Play system updates. Before 12 an app only gets it by asking for it, here.
/// Messages are sealed before they are sent and don't depend on this. Passwords, names and
/// who is writing to whom do.</para>
///
/// <para><b>It covers the whole process</b>, headless push included, because it replaces
/// the default that <c>AndroidMessageHandler</c> uses. Link must therefore not give that
/// handler an SSL socket factory or certificate check of its own.</para>
///
/// <para><b>It is allowed to fail.</b> A phone with no Play Services, or an old one, keeps
/// the TLS it came with, which is what it had before.</para>
///
/// <para><b>It can be older than the phone's own.</b> Android 10 and 11 have TLS 1.3. A
/// Play Services that hasn't been updated since 2020 offers only 1.2, and would take
/// that away. So what each offers is compared, and the phone's own is put back if
/// Google's would lose it 1.3.</para>
/// </summary>
public static class SecurityProvider
{
	private const string Tls13 = "TLSv1.3";

	/// <summary>Where Java keeps the names of the default socket factories. Installing changes them.</summary>
	private static readonly string[] FactoryProperties =
		["ssl.SocketFactory.provider", "ssl.ServerSocketFactory.provider"];

	/// <summary>How long a request waits for it. Well inside the client's own 20 seconds.</summary>
	public static readonly TimeSpan WaitLimit = TimeSpan.FromSeconds(5);

	private static Task<Exception?> _installing = Task.FromResult<Exception?>(null);

	/// <summary>Android 12 and up are updated by Google and need nothing from the app.</summary>
	public static bool IsNeeded => !OperatingSystem.IsAndroidVersionAtLeast(31);

	/// <summary>Finished once the provider is in place, or can't be. It doesn't fault.</summary>
	public static Task Ready => _installing;

	/// <summary>
	/// Starts installing it. Called before anything else in the process, and off the main
	/// thread, because it loads code from Play Services and would hold up the first screen.
	/// </summary>
	public static void Start(Context context)
	{
		if (IsNeeded)
		{
			_installing = Task.Run(() => Install(context));
		}
	}

	/// <summary>Says how it went. Separate, because it starts before there is a log.</summary>
	public static async Task ReportAsync()
	{
		if (!IsNeeded)
		{
			return;
		}

		var failure = await _installing.ConfigureAwait(false);

		if (failure is null)
		{
			Log.Information("Google Play Services' TLS is in use");
		}
		else
		{
			Log.Warning(failure, "Google Play Services' TLS is not in use; using the phone's own");
		}
	}

	private static Exception? Install(Context context)
	{
		try
		{
			var hadTls13 = OffersTls13();
			var factories = FactoryProperties.Select(Security.GetProperty).ToArray();

			ProviderInstaller.InstallIfNeeded(context);

			if (!hadTls13 || OffersTls13())
			{
				return null;
			}

			PutBack(factories);

			return new NotSupportedException("Play Services is out of date: it has no TLS 1.3, and this phone does.");
		}
		catch (GooglePlayServicesRepairableException ex)
		{
			// Play Services is there but old or switched off. Not worth interrupting
			// somebody over: it is tried again the next time Link starts.
			return ex;
		}
		catch (GooglePlayServicesNotAvailableException ex)
		{
			return ex;
		}
#pragma warning disable CA1031 // Deliberately broad: nothing here is worth stopping Link from starting.
		catch (Exception ex)
#pragma warning restore CA1031
		{
			return ex;
		}
	}

	private static bool OffersTls13() =>
		NewContext().DefaultSSLParameters?.GetProtocols()?.Contains(Tls13) == true;

	/// <summary>Made new each time: Java remembers the default one, whichever provider it came from.</summary>
	private static SSLContext NewContext()
	{
		var context = SSLContext.GetInstance("TLS")
			?? throw new NoSuchAlgorithmException("TLS");
		context.Init(null, null, null);

		return context;
	}

	/// <summary>Undoes the install: the provider, and the defaults it replaced.</summary>
	private static void PutBack(string?[] factories)
	{
		Security.RemoveProvider(ProviderInstaller.ProviderName);

		for (var i = 0; i < factories.Length; i++)
		{
			Security.SetProperty(FactoryProperties[i], factories[i] ?? string.Empty);
		}

		var own = NewContext();
		SSLContext.Default = own;
		HttpsURLConnection.DefaultSSLSocketFactory = own.SocketFactory;
	}
}
