using System.Globalization;
using TheBleedingDeacons.Intergroup.Link.Models;
using Xunit;

namespace TheBleedingDeacons.Intergroup.Link.Tests;

public sealed class DeviceChangeTests
{
	private static readonly CultureInfo English = CultureInfo.GetCultureInfo("en-GB");

	[Theory]
	[InlineData("enrol", "A new phone was added to your Link account. If this wasn't you, contact the intergroup.")]
	[InlineData("replaceKey", "A phone on your Link account was given a new key. If this wasn't you, contact the intergroup.")]
	[InlineData("takeOver", "Your Link account was moved to another phone. If this wasn't you, contact the intergroup.")]
	public void ANoticeIsReadFromItsPushAndSaysWhatHappened(string kind, string text)
	{
		var notice = DeviceNotice.FromPush(new Dictionary<string, string>
		{
			["v"] = "1",
			["t"] = "device",
			["e"] = "abc123",
			["kind"] = kind,
		});

		Assert.Equal(new DeviceNotice("abc123", kind), notice);
		Assert.Equal(text, notice!.Text);
	}

	[Fact]
	public void AMessagePushIsNotANotice() =>
		Assert.Null(DeviceNotice.FromPush(new Dictionary<string, string> { ["v"] = "1", ["id"] = "1", ["c"] = "ciphertext", ["p"] = "payload" }));

	[Theory]
	[InlineData("signOut")]
	[InlineData("adminRevoke")]
	[InlineData("")]
	public void ANoticeOfAKindThatGivesNoAccessIsIgnored(string kind) =>
		Assert.Null(DeviceNotice.FromPush(new Dictionary<string, string> { ["t"] = "device", ["e"] = "abc", ["kind"] = kind }));

	[Fact]
	public void ANoticeWithoutAnEntryIsIgnored() =>
		Assert.Null(DeviceNotice.FromPush(new Dictionary<string, string> { ["t"] = "device", ["kind"] = "enrol" }));

	[Fact]
	public void ANoticePushedTwiceIsKeyedTheSameAndApartFromOthers()
	{
		var first = new DeviceNotice("abc123", "enrol");

		Assert.Equal(first.NotificationId, new DeviceNotice("abc123", "enrol").NotificationId);
		Assert.NotEqual(first.NotificationId, new DeviceNotice("abc124", "enrol").NotificationId);
		Assert.True(first.NotificationId >= 0);
	}

	[Fact]
	public void TheBannerSaysWhenInThePhonesOwnTime()
	{
		var change = new DeviceChange { Kind = "enrol", At = new DateTimeOffset(2026, 7, 1, 21, 24, 0, TimeSpan.Zero) };
		var london = TimeZoneInfo.CreateCustomTimeZone("BST", TimeSpan.FromHours(1), "BST", "BST");

		Assert.Equal(
			"A new phone was added to your account on 1 Jul 2026 at 22:24. If this wasn't you, contact the intergroup.",
			change.Warning(london, English));
		Assert.Equal("1 Jul 2026, 22:24", change.When(london, English));
	}

	[Theory]
	[InlineData("enrol", "member", "google.com", "android", null, "Phone added", "Android · signed in with Google")]
	[InlineData("replaceKey", "member", "custom", "ios", null, "Phone given a new key", "iPhone · signed in with a password")]
	[InlineData("takeOver", "member", "apple.com", "ios", false, "Moved to another phone", "iPhone · signed in with Apple · key not proved")]
	[InlineData("takeOver", "member", "apple.com", "ios", true, "Moved to another phone", "iPhone · signed in with Apple")]
	[InlineData("adminRemove", "site", "", "android", null, "Phone removed by the intergroup", "Android · by the intergroup")]
	[InlineData("signOut", "device", "custom", "android", null, "Phone signed out", "Android")]
	[InlineData("somethingNew", "member", "", "", null, "Phone changed", "signed in")]
	public void EachChangeReadsAsWords(
		string kind, string actor, string provider, string platform, bool? keyProved, string headline, string detail)
	{
		var change = new DeviceChange
		{
			Kind = kind,
			Actor = actor,
			SignInProvider = provider,
			Platform = platform,
			KeyProved = keyProved,
		};

		Assert.Equal(headline, change.Headline);
		Assert.Equal(detail, change.Detail);
	}
}
