using System.Globalization;
using Reqnroll;
using Shouldly;
using TheBleedingDeacons.Intergroup.Link.Models;
using TheBleedingDeacons.Intergroup.Link.Services;
using TheBleedingDeacons.Intergroup.Link.Services.Interfaces;
using TheBleedingDeacons.Intergroup.Link.Specs.Support;

namespace TheBleedingDeacons.Intergroup.Link.Specs.Steps;

/// <summary>
/// Who has joined Link, and which welcome cards the phone shows. Every time is on
/// one day, in UTC, and it is 18:00.
/// </summary>
[Binding]
public sealed class WelcomeSteps(World world)
{
	private static readonly DateTimeOffset Day = new(2026, 12, 4, 0, 0, 0, TimeSpan.Zero);

	private readonly Mark _mark = new();
	private readonly Clock _clock = new() { Now = Day.AddHours(18) };

	private Welcomes? _welcomes;
	private (bool Read, IReadOnlyList<Welcome> Cards) _checked;
	private JoinNotice? _notice;

	/// <summary>One for the scenario, as the app has one, so the names it learns are kept.</summary>
	private Welcomes Welcomes => _welcomes ??= new(world.Fellowship, world.Fellowship, world.Sessions, _mark, _clock);

	[Given(@"^this phone is member (\d+)'s device ""(.+)""$")]
	public void ThisPhone(long memberId, string deviceId) =>
		world.Sessions.Session = new() { Token = "device-token", MemberId = memberId, FirebaseDeviceId = deviceId };

	[Given(@"^this phone first looked at (\d\d:\d\d)$")]
	public void FirstLookedAt(string time) => _mark.Value = new WelcomeState(DeviceId, At(time), []).ToString();

	[Given(@"^this phone first looked (\d+) days ago$")]
	public void FirstLookedDaysAgo(int days) => _mark.Value = new WelcomeState(DeviceId, _clock.Now.AddDays(-days), []).ToString();

	[Given(@"^this phone has never looked$")]
	public void NeverLooked() => _mark.Value = string.Empty;

	[Given(@"^the directory lists member (\d+) as ""(.+)"" and member (\d+) as ""(.+)""$")]
	public void Directory(long first, string firstName, long second, string secondName) =>
		world.Fellowship.Directory = new FellowshipDirectory
		{
			Members =
			[
				new DirectoryMember { Id = 7, Name = "Dave C" },
				new DirectoryMember { Id = first, Name = firstName },
				new DirectoryMember { Id = second, Name = secondName },
			],
		};

	[Given(@"^the directory can't be reached$")]
	public void DirectoryUnreachable() => world.Fellowship.Directory = FellowshipDirectory.Empty;

	[Given(@"^member (\d+) joined at (\d\d:\d\d)$")]
	public void JoinedAt(long memberId, string time) => world.Fellowship.NewFellows.Add(new NewFellow(memberId, At(time)));

	[Given(@"^member (\d+) joined (\d+) days ago$")]
	public void JoinedDaysAgo(long memberId, int days) =>
		world.Fellowship.NewFellows.Add(new NewFellow(memberId, _clock.Now.AddDays(-days)));

	[Given(@"^the record of joins can't be read$")]
	public void Unreadable() => world.Fellowship.NewFellowsAvailable = false;

	[Given(@"^the member has cleared the card for member (\d+)$")]
	public async Task Cleared(long memberId) => await Welcomes.ClearAsync(memberId);

	[Given(@"^the member cleared the card for member (\d+) while this phone was device ""(.+)""$")]
	public async Task ClearedEarlier(long memberId, string deviceId)
	{
		var now = world.Sessions.Session;

		world.Sessions.Session = now! with { FirebaseDeviceId = deviceId };
		await Welcomes.ClearAsync(memberId);
		world.Sessions.Session = now;
	}

	[Given(@"^the phone has checked who has joined$")]
	[When(@"^the phone checks who has joined$")]
	public async Task Checks() => _checked = await Welcomes.CheckAsync();

	[When(@"^a push arrives with type ""(.*)"" and member ""(.*)""$")]
	public void PushArrives(string type, string member) =>
		_notice = JoinNotice.FromPush(new Dictionary<string, string>(StringComparer.Ordinal)
		{
			["v"] = "1",
			["t"] = type,
			["m"] = member,
		});

	[Then(@"^it shows ""(.+)""$")]
	public void Shows(string text)
	{
		_checked.Read.ShouldBeTrue();
		_checked.Cards.Select(card => card.Text).ShouldBe([text]);
	}

	[Then(@"^it shows cards for (.+)$")]
	public void ShowsCardsFor(string names)
	{
		var wanted = names
			.Replace(" and ", ", ", StringComparison.Ordinal)
			.Split(", ")
			.Select(name => name.Trim('"'))
			.ToList();

		_checked.Read.ShouldBeTrue();
		_checked.Cards.Select(card => card.Name).ToList().ShouldBe(wanted);
	}

	[Then(@"^it shows no cards$")]
	public void ShowsNoCards()
	{
		_checked.Read.ShouldBeTrue();
		_checked.Cards.ShouldBeEmpty();
	}

	[Then(@"^the check couldn't be made$")]
	public void CouldNotCheck() => _checked.Read.ShouldBeFalse();

	[Then(@"^the directory was asked once$")]
	public void DirectoryAskedOnce() => world.Fellowship.DirectoryRequests.ShouldBe(1);

	[Then(@"^it is a notice that member (\d+) joined$")]
	public void IsNotice(long memberId) => _notice.ShouldBe(new JoinNotice(memberId));

	[Then(@"^it is not a join notice$")]
	public void IsNotNotice() => _notice.ShouldBeNull();

	private string DeviceId => world.Sessions.Session!.FirebaseDeviceId;

	private static DateTimeOffset At(string time) =>
		Day + TimeSpan.ParseExact(time, @"hh\:mm", CultureInfo.InvariantCulture);

	/// <summary>Preferences, stood in for.</summary>
	private sealed class Mark : IWelcomeMark
	{
		public string Value { get; set; } = string.Empty;
	}

	private sealed class Clock : TimeProvider
	{
		public DateTimeOffset Now { get; init; }

		public override DateTimeOffset GetUtcNow() => Now;
	}
}
