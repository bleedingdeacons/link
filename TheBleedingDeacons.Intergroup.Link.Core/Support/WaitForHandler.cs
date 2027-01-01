namespace TheBleedingDeacons.Intergroup.Link.Support;

/// <summary>
/// Holds requests back until something they depend on is ready, for a limited time.
/// </summary>
/// <remarks>
/// <para>On Android 7 to 11 that is Google's newer TLS code, which takes a moment to
/// install: see SecurityProvider. A request sent before it is in place would use the
/// phone's own older code instead.</para>
///
/// <para><b>It never stops a request.</b> If the preparation fails, or takes longer than
/// the limit, the request goes anyway. Once the limit has been reached nothing waits
/// again, so a preparation that never finishes costs one delay and not one for each
/// request.</para>
/// </remarks>
public sealed class WaitForHandler : DelegatingHandler
{
	private readonly Task _ready;
	private readonly TimeSpan _limit;
	private volatile bool _gaveUp;

	public WaitForHandler(Task ready, TimeSpan limit, HttpMessageHandler innerHandler)
		: base(innerHandler)
	{
		_ready = ready ?? throw new ArgumentNullException(nameof(ready));
		_limit = limit;
	}

	protected override async Task<HttpResponseMessage> SendAsync(
		HttpRequestMessage request,
		CancellationToken cancellationToken)
	{
		if (!_ready.IsCompleted && !_gaveUp)
		{
			await WaitAsync(cancellationToken).ConfigureAwait(false);
		}

		return await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
	}

	/// <summary>The synchronous path waits too, as <see cref="UserAgentHandler"/> labels both.</summary>
	protected override HttpResponseMessage Send(
		HttpRequestMessage request,
		CancellationToken cancellationToken)
	{
		if (!_ready.IsCompleted && !_gaveUp)
		{
			WaitAsync(cancellationToken).GetAwaiter().GetResult();
		}

		return base.Send(request, cancellationToken);
	}

	private async Task WaitAsync(CancellationToken cancellationToken)
	{
		try
		{
			await _ready.WaitAsync(_limit, cancellationToken).ConfigureAwait(false);
		}
		catch (TimeoutException) when (!_ready.IsCompleted)
		{
			_gaveUp = true;
		}
#pragma warning disable CA1031 // Deliberately broad: a failed preparation is not a reason to fail the request.
		catch (Exception) when (!cancellationToken.IsCancellationRequested)
#pragma warning restore CA1031
		{
			// Whoever started the preparation says why it failed.
		}
	}
}
