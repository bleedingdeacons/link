using System.Net;
using TheBleedingDeacons.Intergroup.Link.Support;
using Xunit;

namespace TheBleedingDeacons.Intergroup.Link.Tests;

/// <summary>Requests wait for the phone's TLS to be brought up to date, and are never lost to it.</summary>
public class WaitForHandlerTests
{
	private static readonly Uri Address = new("https://example.org/");
	private static readonly TimeSpan Long = TimeSpan.FromMinutes(1);
	private static readonly TimeSpan Short = TimeSpan.FromMilliseconds(50);

	private static CancellationToken Token => TestContext.Current.CancellationToken;

	[Fact]
	public async Task ARequestWaitsUntilItIsReady()
	{
		var ready = new TaskCompletionSource();
		var (client, sent) = Client(ready.Task, Long);
		using var _ = client;

		var request = client.GetAsync(Address, Token);
		Assert.Equal(0, sent.Count);
		Assert.False(request.IsCompleted);

		ready.SetResult();
		using var response = await request;

		Assert.Equal(1, sent.Count);
	}

	[Fact]
	public async Task ARequestGoesAnywayWhenThePreparationFails()
	{
		var ready = new TaskCompletionSource();
		var (client, sent) = Client(ready.Task, Long);
		using var _ = client;

		var request = client.GetAsync(Address, Token);
		ready.SetException(new InvalidOperationException("No Play Services"));
		using var response = await request;

		Assert.Equal(HttpStatusCode.OK, response.StatusCode);
		Assert.Equal(1, sent.Count);
	}

	[Fact]
	public async Task OnlyTheFirstRequestPaysForAPreparationThatNeverFinishes()
	{
		var (client, sent) = Client(new TaskCompletionSource().Task, Short);
		using var _ = client;

		using var first = await client.GetAsync(Address, Token);
		var second = client.GetAsync(Address, Token);

		// The handler underneath answers at once, so not waiting means already done.
		Assert.True(second.IsCompleted);
		using var response = await second;
		Assert.Equal(2, sent.Count);
	}

	[Fact]
	public async Task ACancelledRequestStopsWaitingAndIsNotSent()
	{
		var (client, sent) = Client(new TaskCompletionSource().Task, Long);
		using var _ = client;
		using var cancel = CancellationTokenSource.CreateLinkedTokenSource(Token);

		var request = client.GetAsync(Address, cancel.Token);
		await cancel.CancelAsync();

		await Assert.ThrowsAnyAsync<OperationCanceledException>(() => request);
		Assert.Equal(0, sent.Count);
	}

	[Fact]
	public void TheSynchronousPathWaitsForTheLimitAndThenSends()
	{
		var (client, sent) = Client(new TaskCompletionSource().Task, Short);
		using var _ = client;
		using var request = new HttpRequestMessage(HttpMethod.Get, Address);

		using var response = client.Send(request, Token);

		Assert.Equal(1, sent.Count);
	}

	private static (HttpClient Client, CountingHandler Sent) Client(Task ready, TimeSpan limit)
	{
		var sent = new CountingHandler();

		return (new HttpClient(new WaitForHandler(ready, limit, sent)), sent);
	}

	private sealed class CountingHandler : HttpMessageHandler
	{
		public int Count { get; private set; }

		protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
			Task.FromResult(Send(request, cancellationToken));

		protected override HttpResponseMessage Send(HttpRequestMessage request, CancellationToken cancellationToken)
		{
			Count++;

			return new HttpResponseMessage(HttpStatusCode.OK);
		}
	}
}
