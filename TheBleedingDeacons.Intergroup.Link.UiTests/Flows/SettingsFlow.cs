using TheBleedingDeacons.Intergroup.Link.UiTests.Support;

namespace TheBleedingDeacons.Intergroup.Link.UiTests.Flows;

/// <summary>Settings, the record of the member's phones, and signing out.</summary>
public sealed class SettingsFlow : UiTest
{
	[Fact]
	public void Switches_and_style_are_remembered()
	{
		SignIn();
		OpenSettings();
		var pulled = Phone.ScrollTo("SettingsPullToRefresh").Checked;
		var listed = Phone.ScrollTo("SettingsOnlyRegistered").Checked;
		Phone.Set("SettingsPullToRefresh", !pulled);
		Phone.Set("SettingsOnlyRegistered", !listed);
		Phone.ScrollAndTap("SettingsStyleGreen");

		Phone.Restart();
		Phone.See("MessagesPage");
		OpenSettings();

		Phone.SeeSet("SettingsOnlyRegistered", !listed);
		Phone.SeeSet("SettingsPullToRefresh", !pulled);
		Phone.SeeSet("SettingsStyleGreen", on: true);
	}

	[Fact]
	public void Pulling_the_list_checks_for_new_messages_once_it_is_switched_on()
	{
		SignIn();
		OpenSettings();
		Phone.Set("SettingsPullToRefresh", on: true);
		Phone.Back();
		Phone.SeeText("Pull down to check for new ones.");

		StandIn.Deliver(StandIn.Dave, "Pulled down", "Here it is.");
		Phone.Pull("MessagesRefresh");

		Phone.SeeText("MessagesSubject", "Pulled down");
	}

	[Fact]
	public void Cleared_messages_do_not_come_back()
	{
		SignIn();
		Receive(StandIn.Dave, "Last year's minutes", "All of them.");
		OpenSettings();
		Phone.ScrollAndTap("SettingsClear");
		Phone.SeeText("Clear messages on this phone?");
		Phone.TapText("Clear");
		Phone.ScrollTo("SettingsNotice");
		Phone.SeeText("SettingsNotice", "have been cleared");

		Phone.Back();
		Receive(StandIn.Jo, "This year's minutes", "So far.");
		Assert.False(Phone.Look().HasText("Last year's minutes"));
	}

	[Fact]
	public void Another_phone_on_the_account_is_reported_until_the_member_says_it_was_them()
	{
		SignIn();
		StandIn.AddAnotherPhone();
		CheckForNew();
		Phone.SeeText("MessagesDeviceWarningText", "A new phone was added to your account");

		Phone.Tap("MessagesSeeDevices");
		Phone.See("DeviceHistoryPage");
		Phone.SeeText("DeviceHistoryHeadline", "Phone added");
		Phone.SeeText("DeviceHistoryDetail", "This phone");
		Phone.Back();

		Phone.Tap("MessagesThatWasMe");
		Phone.SeeNo("MessagesPage", "MessagesDeviceWarning");
		Phone.Restart();
		Phone.SeeNo("MessagesPage", "MessagesDeviceWarning");
	}

	[Fact]
	public void Signing_out_takes_the_phone_off_the_list_and_its_messages_with_it()
	{
		SignIn();
		Receive(StandIn.Dave, "For this member only", "Private.");
		OpenSettings();
		Phone.ScrollAndTap("SettingsSignOut");
		Phone.SeeText("the messages on it are deleted");
		Phone.TapText("Sign out");

		Phone.See("SignInPage");
		Assert.Equal(1, StandIn.SignOuts);
		Phone.Restart();
		Phone.See("SignInPage");
	}

	[Fact]
	public void What_a_backup_is_is_said_before_one_is_made()
	{
		SignIn();
		OpenSettings();
		Phone.ScrollAndTap("SettingsBackUp");

		Phone.ScrollTo("SettingsBackupIs");
		Phone.SeeText("SettingsBackupIs", "the intergroup cannot erase it");
	}
}
