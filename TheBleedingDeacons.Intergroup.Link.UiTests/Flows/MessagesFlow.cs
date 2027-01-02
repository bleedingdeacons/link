using TheBleedingDeacons.Intergroup.Link.UiTests.Support;

namespace TheBleedingDeacons.Intergroup.Link.UiTests.Flows;

/// <summary>Messages arriving, being read and being deleted.</summary>
public sealed class MessagesFlow : UiTest
{
	[Fact]
	public void A_message_arrives_opens_and_is_marked_received_and_read()
	{
		SignIn();
		var id = Receive(StandIn.Dave, "Intergroup meeting moved", "Same room, the 14th.");
		Phone.SeeText("MessagesSummary", "Dave B");
		Phone.SeeText("MessagesSubject", "Same room, the 14th.");
		Eventually("the receipt that it arrived", () => StandIn.Receipts.Contains($"receivedAt {id}"));
		Assert.DoesNotContain($"readAt {id}", StandIn.Receipts);

		OpenConversation("Intergroup meeting moved");

		Phone.SeeText("ConversationBody", "Same room, the 14th.");
		Eventually("the receipt that it was read", () => StandIn.Receipts.Contains($"readAt {id}"));
	}

	[Fact]
	public void A_deleted_conversation_stays_deleted()
	{
		SignIn();
		Receive(StandIn.Jo, "Keep this one", "Yes.");
		Receive(StandIn.Dave, "Delete this one", "No.");

		Phone.HoldText("MessagesSubject", "Delete this one");
		Phone.Tap("MessagesDelete");
		Phone.SeeText("Delete this conversation?");
		Phone.TapText("Delete");
		Phone.See("MessagesCompose");

		// The intergroup still has it, and sends it again.
		Phone.Restart();
		Phone.SeeText("MessagesSubject", "Keep this one");
		Receive(StandIn.Jo, "One more", "To show it has synced.");
		Assert.False(Phone.Look().HasText("Delete this one"));
	}

	[Fact]
	public void With_no_signal_the_messages_on_the_phone_are_still_there()
	{
		SignIn();
		Receive(StandIn.Dave, "Before the tunnel", "Still here.");

		LoseSignal();
		CheckForNew();

		Phone.See("MessagesOffline");
		OpenConversation("Before the tunnel");
		Phone.SeeText("ConversationBody", "Still here.");
	}

	[Fact]
	public void The_way_to_put_it_right_is_in_Settings_the_first_time_a_member_looks()
	{
		SignIn();
		StandIn.DeliverUnopenable(StandIn.Dave, "Sealed to another key");
		CheckForNew();
		Phone.See("MessagesKeyFault");

		OpenSettings();

		Phone.ScrollTo("SettingsReplaceKey");
	}

	[Fact]
	public void A_message_that_will_not_open_is_put_right_with_a_new_key()
	{
		SignIn();

		// The flow above is about a member who has not looked in Settings before.
		OpenSettings();
		Phone.Back();
		StandIn.DeliverUnopenable(StandIn.Dave, "Sealed to another key");
		CheckForNew();
		Phone.See("MessagesKeyFault");

		OpenSettings();
		Phone.ScrollAndTap("SettingsReplaceKey");
		Phone.TapText("Continue");
		Phone.Type("SettingsKeyEmail", StandIn.Email);
		Phone.Type("SettingsKeyPassword", StandIn.Password);
		Phone.ScrollAndTap("SettingsReplaceKeyPassword");
		Phone.ScrollTo("SettingsNotice");
		Phone.SeeText("SettingsNotice", "This phone has a new key.");

		Phone.Back();
		Receive(StandIn.Dave, "Sealed to the new key", "And it opens.");
		Phone.SeeNo("MessagesPage", "MessagesKeyFault");
	}

	[Fact]
	public void A_phone_the_intergroup_signs_out_is_told()
	{
		SignIn();

		StandIn.Revoked = true;
		CheckForNew();

		Phone.SeeText("This phone has been signed out");
	}
}
