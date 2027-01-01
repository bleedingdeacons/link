using TheBleedingDeacons.Intergroup.Link.UiTests.Support;

namespace TheBleedingDeacons.Intergroup.Link.UiTests.Flows;

/// <summary>What the app's connections are made with, and what happens when one is cut off.</summary>
public sealed class ConnectionFlow : UiTest
{
	/// <summary>The first Android whose own TLS is new enough: 12.</summary>
	private const int NewEnough = 31;

	[Fact]
	public void Before_Android_12_Link_asks_Google_Play_Services_for_its_TLS()
	{
		SignIn();

		var log = Phone.Log();

		if (Phone.ApiLevel < NewEnough)
		{
			// Or "is not in use", on a phone whose Play Services is older than its own TLS.
			Assert.Matches("Google Play Services' TLS is (not )?in use", log);
		}
		else
		{
			Assert.DoesNotContain("Google Play Services' TLS", log, StringComparison.Ordinal);
		}
	}

	[Fact]
	public void A_connection_cut_off_while_signing_in_says_the_intergroup_could_not_be_reached()
	{
		Phone.StartFresh();
		StandIn.HangsUp = true;
		TypePassword(StandIn.Password);

		Phone.SeeText("SignInError", "Could not reach the intergroup");
	}

	[Fact]
	public void A_connection_cut_off_while_looking_for_messages_leaves_Link_open()
	{
		SignIn();
		Receive(StandIn.Dave, "Before the tunnel", "Still here.");

		StandIn.HangsUp = true;
		CheckForNew();

		Phone.See("MessagesOffline");
		Phone.SeeText("MessagesSubject", "Before the tunnel");
	}
}
