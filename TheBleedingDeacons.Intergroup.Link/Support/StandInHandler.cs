#if LINK_UITESTS
namespace TheBleedingDeacons.Intergroup.Link.Support;

/// <summary>
/// Sends every request a UI-test build makes to the stand-in on the PC, the
/// intergroup's and Google's alike, so a test never touches either.
/// </summary>
internal sealed class StandInHandler(HttpMessageHandler inner) : DelegatingHandler(inner)
{
	protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
	{
		ArgumentNullException.ThrowIfNull(request);
		request.RequestUri = UiTestSettings.StandInUri(request.RequestUri!);
		return base.SendAsync(request, cancellationToken);
	}
}
#endif
