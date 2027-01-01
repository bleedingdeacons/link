using TheBleedingDeacons.Intergroup.Link.UiTests.Support;

namespace TheBleedingDeacons.Intergroup.Link.UiTests.Flows;

/// <summary>Getting in, and what a member is told when they can't.</summary>
public sealed class SignInFlow : UiTest
{
	[Fact]
	public void A_password_signs_the_phone_in_and_it_stays_signed_in()
	{
		SignIn();

		Phone.SeeText("MessagesEmpty", "No messages");
		var phone = Assert.Single(StandIn.Phones);
		Assert.Equal("android", (string?)phone["platform"]);
		Assert.NotEmpty((string?)phone["kemPublicKey"] ?? string.Empty);
		Assert.NotEmpty((string?)phone["signingPublicKey"] ?? string.Empty);

		Phone.Restart();
		Phone.See("MessagesPage");
		Assert.Single(StandIn.Phones);
	}

	[Fact]
	public void A_wrong_password_says_so_and_adds_no_phone()
	{
		Phone.StartFresh();
		TypePassword("not-the-password");

		Phone.SeeText("SignInError", "do not match");
		Assert.Empty(StandIn.Phones);
	}

	[Fact]
	public void With_no_signal_the_sign_in_says_it_could_not_reach_the_intergroup()
	{
		Phone.StartFresh();
		LoseSignal();
		TypePassword(StandIn.Password);

		Phone.SeeText("SignInError", "Could not reach the intergroup");
	}

	[Fact]
	public void A_code_from_the_email_sets_a_new_password()
	{
		Phone.StartFresh();
		Phone.Type("SignInEmail", StandIn.Email);
		Phone.ScrollAndTap("SignInSettingPassword");
		Phone.ScrollAndTap("SignInEmailCode");
		Phone.SeeText("SignInNotice", "a code is on its way");
		Assert.Equal([StandIn.Email], StandIn.CodesAskedFor);

		Phone.Type("SignInResetCode", StandIn.ResetCode);
		Phone.Type("SignInNewPassword", "second-password");
		Phone.ScrollAndTap("SignInSetPassword");
		Phone.SeeText("SignInNotice", "Password set");

		// The page has filled the new password in.
		Phone.ScrollAndTap("SignInSubmit");
		Phone.See("MessagesPage");
		Assert.Equal("second-password", StandIn.Password);
	}
}
