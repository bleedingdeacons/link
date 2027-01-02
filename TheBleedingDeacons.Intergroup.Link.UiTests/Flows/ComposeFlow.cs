using TheBleedingDeacons.Intergroup.Link.UiTests.Support;

namespace TheBleedingDeacons.Intergroup.Link.UiTests.Flows;

/// <summary>Writing messages. The stand-in opens each with the key of the member it is for.</summary>
public sealed class ComposeFlow : UiTest
{
	[Fact]
	public void A_new_message_is_sealed_to_its_recipient_and_shows_when_they_read_it()
	{
		SignIn();
		Phone.Tap("MessagesCompose");
		Phone.See("ComposePage");
		Address(StandIn.Dave);
		Phone.SeeEnabled("ComposeSend", enabled: false);
		Phone.Type("ComposeSubject", "Tea rota");
		Phone.Type("ComposeBody", "Can you do Tuesday?");
		Phone.ScrollAndTap("ComposeSend");

		Phone.SeeText("MessagesSummary", "To Dave B");
		var (message, to) = Assert.Single(StandIn.Sent);
		Assert.Equal(("Tea rota", "Can you do Tuesday?", "Pat N"), (message.Subject, message.Body, message.Sender));
		Assert.Equal([StandIn.Dave.Id], to);

		StandIn.MarkSeen(message.Id, read: true);
		Phone.Restart();
		OpenConversation("Tea rota");
		Phone.SeeText("ConversationReceipt", "Read");
	}

	[Fact]
	public void A_reply_joins_the_conversation_it_answers()
	{
		SignIn();
		var id = Receive(StandIn.Dave, "Who has the keys?", "I do not.");
		OpenConversation("Who has the keys?");
		Phone.Tap("ConversationReply");

		Phone.SeeText("ComposeChosenName", "Dave B");
		Phone.SeeText("ComposeReplyingTo", "Who has the keys?");
		Phone.Type("ComposeBody", "I have them.");
		Phone.ScrollAndTap("ComposeSend");

		Phone.SeeText("ConversationReplied", "You replied");
		Phone.SeeNo("ConversationPage", "ConversationReplySubject");
		var (message, to) = Assert.Single(StandIn.Sent);
		Assert.Equal((id, "Re: Who has the keys?"), (message.ReplyToId, message.Subject));
		Assert.Equal([StandIn.Dave.Id], to);
		Phone.Back();
		Phone.SeeText("MessagesSummary", "1 reply");
	}

	[Fact]
	public void A_forward_quotes_the_original_and_is_addressed_to_nobody()
	{
		SignIn();
		Receive(StandIn.Dave, "New venue", "The library, from May.");
		OpenConversation("New venue");
		Phone.Tap("ConversationForward");

		Phone.SeeText("ComposeForwarding", "New venue");
		Phone.SeeNo("ComposePage", "ComposeChosenName");
		Address(StandIn.Jo);
		Phone.ScrollAndTap("ComposeSend");

		Phone.See("ConversationPage");
		var (message, to) = Assert.Single(StandIn.Sent);
		Assert.Contains("The library, from May.", message.Body, StringComparison.Ordinal);
		Assert.Equal(0, message.ReplyToId);
		Assert.Equal([StandIn.Jo.Id], to);
	}

	[Fact]
	public void Somebody_who_has_just_joined_can_be_welcomed()
	{
		SignIn();
		StandIn.Join(StandIn.Jo);
		CheckForNew();
		Phone.SeeText("MessagesWelcomeText", "Jo B has joined Link.");

		Phone.TapTwice("MessagesWelcome");

		Phone.SeeText("ComposeChosenName", "Jo B");
		Phone.SeeText("ComposeBody", "Welcome to Link, Jo!");
		Phone.ScrollAndTap("ComposeSend");
		Phone.SeeText("MessagesSummary", "To Jo B");
		Assert.Equal([StandIn.Jo.Id], Assert.Single(StandIn.Sent).To);
		Phone.SeeNo("MessagesPage", "MessagesWelcome");
	}
}
