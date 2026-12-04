using TheBleedingDeacons.Intergroup.Link.Models;
using TheBleedingDeacons.Intergroup.Link.Services;
using Xunit;

namespace TheBleedingDeacons.Intergroup.Link.Tests;

public sealed class WelcomeTests
{
	private static readonly DateTimeOffset Noon = new(2026, 12, 4, 12, 0, 0, TimeSpan.Zero);

	[Theory]
	[InlineData("Sue B", "Sue")]
	[InlineData("  Tom  ", "Tom")]
	[InlineData("Cher", "Cher")]
	public void AWelcomeGreetsThemByFirstName(string name, string first)
	{
		var welcome = new Welcome(8, name, Noon);

		Assert.Equal(first, welcome.FirstName);
		Assert.Equal($"Welcome to Link, {first}!", welcome.Body);
		Assert.Equal($"{name} has joined Link.", welcome.Text);
	}

	[Fact]
	public void TheNotificationNamesThemOnlyWhenTheNameIsKnown()
	{
		Assert.Equal("Sue B has joined Link. Open Link to welcome them.", JoinNotice.Text("Sue B"));
		Assert.Equal("Somebody new has joined Link. Open Link to welcome them.", JoinNotice.Text(null));
		Assert.Equal("Somebody new has joined Link. Open Link to welcome them.", JoinNotice.Text("  "));
	}

	[Theory]
	[InlineData(1)]
	[InlineData(8)]
	[InlineData(long.MaxValue)]
	public void AJoinNoticeIsKeyedOnTheMemberBelowEveryMessage(long memberId)
	{
		var id = new JoinNotice(memberId).NotificationId;

		Assert.True(id < 0);
		Assert.Equal(id, new JoinNotice(memberId).NotificationId);
	}

	[Fact]
	public void TheMarkSurvivesBeingWrittenAndRead()
	{
		var state = new WelcomeState("d_mine", Noon, [8, 9]);

		var read = WelcomeState.Parse(state.ToString(), "d_mine");

		Assert.NotNull(read);
		Assert.Equal(Noon, read.Since);
		Assert.Equal([8L, 9L], read.Cleared);
	}

	[Theory]
	[InlineData("")]
	[InlineData("d_mine|nonsense|8")]
	[InlineData("d_mine|123")]
	[InlineData("d_other|638000000000000000|8")]
	public void AMarkThatIsntThisDevicesMeansNothing(string mark) =>
		Assert.Null(WelcomeState.Parse(mark, "d_mine"));

	[Fact]
	public void TheMarkKeepsOnlyTheNewestClearedMembers()
	{
		var state = new WelcomeState("d_mine", Noon, [.. Enumerable.Range(1, Welcomes.Remembered + 5).Select(id => (long)id)]);

		var read = WelcomeState.Parse(state.ToString(), "d_mine")!;

		Assert.Equal(Welcomes.Remembered, read.Cleared.Count);
		Assert.Equal(6L, read.Cleared[0]);
	}

	[Fact]
	public void WhoIsDueIsNewestFirstAndLeavesOutTheRest()
	{
		var state = new WelcomeState("d_mine", Noon.AddDays(-40), [9]);

		var due = Welcomes.Due(
			[
				new NewFellow(8, Noon.AddHours(-2)),
				new NewFellow(7, Noon.AddHours(-1)), // the member themself
				new NewFellow(9, Noon.AddHours(-3)), // cleared
				new NewFellow(10, Noon.AddDays(-31)), // too long ago
				new NewFellow(11, Noon.AddMinutes(-5)),
			],
			state,
			self: 7,
			now: Noon);

		Assert.Equal([11L, 8L], due.Select(fellow => fellow.MemberId));
	}
}
