#if LINK_LOCAL
using System.Reflection;
using System.Text.Json;
using Microsoft.Maui.Devices;

namespace TheBleedingDeacons.Intergroup.Link.Support;

/// <summary>
/// What a <c>Debug-&lt;person&gt;</c> build runs on: the intergroup in Docker on
/// the PC, from <c>wp-dev-tools\link-site</c>, and the person it signs in as.
/// Compiled into no other build.
/// </summary>
internal static class LocalSite
{
	/// <summary>
	/// The site's name to its gateway. Nobody can own it, and no request reaches
	/// it: see <see cref="Handler"/>. It is https because Link accepts nothing else.
	/// </summary>
#pragma warning disable S1075 // Made up, and meant to be the same everywhere.
	public const string BaseUrl = "https://intergroup.example";
#pragma warning restore S1075

	public const string ApiKey = "local-site-only";

	private const int Port = 18192;

	/// <summary>Who this build is, from the configuration it was built with.</summary>
	public static Person User { get; } = ReadUser();

	private static Person ReadUser()
	{
		var assembly = Assembly.GetExecutingAssembly();
		var key = assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
			.Single(a => string.Equals(a.Key, "LinkLocalUser", StringComparison.Ordinal)).Value;

		using var stream = assembly.GetManifestResourceStream("users.json")!;
		var people = JsonSerializer.Deserialize<People>(stream, JsonSerializerOptions.Web)!.Users;

		return people.SingleOrDefault(p => string.Equals(p.Key, key, StringComparison.OrdinalIgnoreCase))
			?? throw new InvalidOperationException($"The local site's users.json has nobody called {key}.");
	}

	internal sealed record Person(string Key, string Name, string Email, string Password);

	private sealed record People(IReadOnlyList<Person> Users);

	/// <summary>
	/// Sends every request to the site's gateway on the PC, the intergroup's and
	/// Google's alike, with the host it was meant for as the first part of the path.
	/// </summary>
	internal sealed class Handler(HttpMessageHandler inner) : DelegatingHandler(inner)
	{
		// An emulator reaches the PC's own loopback at 10.0.2.2. A real phone
		// needs "adb reverse tcp:18192 tcp:18192", which link-site's README gives.
		private static readonly string Pc = DeviceInfo.Current.DeviceType == DeviceType.Virtual ? "10.0.2.2" : "127.0.0.1";

		protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
		{
			ArgumentNullException.ThrowIfNull(request);
			var meant = request.RequestUri!;
			request.RequestUri = new Uri($"http://{Pc}:{Port}/{meant.Host}{meant.PathAndQuery}");
			return base.SendAsync(request, cancellationToken);
		}
	}
}
#endif
