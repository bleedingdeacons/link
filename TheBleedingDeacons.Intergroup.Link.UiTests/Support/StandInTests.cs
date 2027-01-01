using TheBleedingDeacons.Intergroup.Link.Models;
using TheBleedingDeacons.Intergroup.Link.Services;
using TheBleedingDeacons.Intergroup.Link.Services.Interfaces;
using TheBleedingDeacons.Intergroup.Link.Support;
using TheBleedingDeacons.Principle.Keys;

namespace TheBleedingDeacons.Intergroup.Link.UiTests.Support;

/// <summary>The stand-in, asked by the client the phone uses. These need no device.</summary>
[Collection(nameof(OnePhoneCollection))]
public sealed class StandInTests : IDisposable
{
	private readonly StandIn _standIn = new();
	private readonly HttpClient _http = new(new StandInHandler(new HttpClientHandler()));
	private readonly DeviceKeys _keys = DeviceKeys.Generate(signing: true);

	public void Dispose()
	{
		_http.Dispose();
		_standIn.Dispose();
	}

	[Fact]
	public async Task It_enrols_the_real_client_and_passes_messages_both_ways()
	{
		var ct = TestContext.Current.CancellationToken;
		var client = Client();
		var enrolled = await client.EnrolAsync(Request(_standIn.Password), ct);
		var token = Assert.IsType<DeviceSession>(enrolled.Session).Token;

		var id = _standIn.Deliver(StandIn.Dave, "Hello", "A body");
		var page = await client.FetchInboxAsync(token, 0, ct);
		var received = MessageEnvelope.Open(Assert.Single(page.Messages).Envelope, _keys);
		Assert.Equal((id, "Hello", StandIn.Dave.Id), (received!.Id, received.Subject, received.SenderId));

		var sent = await client.SendAsync(token, new SendRequest { Subject = "Back", Body = "To you", MemberIds = [StandIn.Jo.Id] }, ct);
		Assert.True(sent.Succeeded, sent.Error);
		var posted = Assert.Single(_standIn.Sent);
		Assert.Equal("Back", posted.Message.Subject);
		Assert.Equal([StandIn.Jo.Id], posted.To);

		_standIn.MarkSeen(sent.MessageId, read: true);
		Assert.Equal(1, Assert.Single((await client.FetchReceiptsAsync(token, [sent.MessageId], ct))!).Read);
		Assert.Empty(_standIn.Unknown);
		Assert.Null(_standIn.Failure);
	}

	[Fact]
	public async Task It_refuses_a_wrong_password()
	{
		var enrolled = await Client().EnrolAsync(Request("somebody-else"), TestContext.Current.CancellationToken);

		Assert.False(enrolled.Succeeded);
		Assert.Empty(_standIn.Phones);
	}

	[Fact]
	public async Task A_phone_the_intergroup_signed_out_is_refused()
	{
		var ct = TestContext.Current.CancellationToken;
		var client = Client();
		var enrolled = await client.EnrolAsync(Request(_standIn.Password), ct);

		_standIn.Revoked = true;

		Assert.Equal(FellowshipFailure.Unauthenticated, (await client.FetchInboxAsync(enrolled.Session!.Token, 0, ct)).Failure);
	}

	private FirebaseFellowshipClient Client()
	{
		var site = new FellowshipConfiguration { BaseUrl = UiTestSettings.BaseUrl };
		return new FirebaseFellowshipClient(_http, new FirebaseConfiguration { ApiKey = UiTestSettings.ApiKey }, site, new SiteClient(_http, site));
	}

	private EnrolmentRequest Request(string password) => new()
	{
		Email = StandIn.Email,
		Password = password,
		Platform = "android",
		Keys = _keys,
	};
}
