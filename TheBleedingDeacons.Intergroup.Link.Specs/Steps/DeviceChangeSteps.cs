using System.Globalization;
using Reqnroll;
using Shouldly;
using TheBleedingDeacons.Intergroup.Link.Models;
using TheBleedingDeacons.Intergroup.Link.Services;
using TheBleedingDeacons.Intergroup.Link.Services.Interfaces;
using TheBleedingDeacons.Intergroup.Link.Specs.Support;

namespace TheBleedingDeacons.Intergroup.Link.Specs.Steps;

/// <summary>
/// The record of changes to the member's devices, and what the phone shows of it.
/// Every time is on one day, in UTC.
/// </summary>
[Binding]
public sealed class DeviceChangeSteps(World world)
{
	private static readonly DateTimeOffset Day = new(2026, 11, 28, 0, 0, 0, TimeSpan.Zero);

	private readonly Mark _mark = new();

	private DeviceChange? _shown;
	private IReadOnlyList<DeviceChange>? _history;

	private DeviceChanges Changes => new(world.Fellowship, world.Sessions, _mark);

	[Given(@"^this phone is device ""(.+)"" on the account$")]
	public void ThisPhone(string deviceId) =>
		world.Sessions.Session = new() { Token = "device-token", MemberId = 7, FirebaseDeviceId = deviceId };

	[Given(@"^this phone is not signed in$")]
	public void NotSignedIn() => world.Sessions.Session = null;

	[Given(@"^this phone joined the account at (\d\d:\d\d)$")]
	public void Joined(string time) => Record("enrol", world.Sessions.Session!.FirebaseDeviceId, time);

	[Given(@"^this phone's joining is not in the record$")]
	public void JoinedBeforeTheRecord() =>
		world.Fellowship.DeviceChanges.RemoveAll(change => change.DeviceId == world.Sessions.Session!.FirebaseDeviceId);

	[Given(@"^phone ""(.+)"" was added at (\d\d:\d\d)$")]
	public void Added(string deviceId, string time) => Record("enrol", deviceId, time);

	[Given(@"^phone ""(.+)"" was given a new key at (\d\d:\d\d)$")]
	public void Rekeyed(string deviceId, string time) => Record("replaceKey", deviceId, time);

	[Given(@"^phone ""(.+)"" was taken over at (\d\d:\d\d)$")]
	public void TakenOver(string deviceId, string time) => Record("takeOver", deviceId, time, keyProved: false);

	[Given(@"^phone ""(.+)"" was signed out by the intergroup at (\d\d:\d\d)$")]
	public void Revoked(string deviceId, string time) => Record("adminRevoke", deviceId, time, actor: "site");

	[Given(@"^the record of changes can't be read$")]
	public void Unreadable() => world.Fellowship.DeviceChangesAvailable = false;

	[Given(@"^the member has said the change at (\d\d:\d\d) was them$")]
	public async Task SaidItWasThem(string time) =>
		await Changes.AcknowledgeAsync(world.Fellowship.DeviceChanges.Single(change => change.At == At(time)));

	[Given(@"^the member said the change at (\d\d:\d\d) was them while this phone was device ""(.+)""$")]
	public async Task SaidItWasThemEarlier(string time, string deviceId)
	{
		var now = world.Sessions.Session;

		world.Sessions.Session = now! with { FirebaseDeviceId = deviceId };
		await Changes.AcknowledgeAsync(new DeviceChange { Kind = "enrol", DeviceId = "d_old", At = At(time) });
		world.Sessions.Session = now;
	}

	[When(@"^the phone checks for changes$")]
	public async Task Checks()
	{
		_shown = await Changes.UnseenAsync();
		_history = await Changes.HistoryAsync();
	}

	[When(@"^the member opens the history$")]
	public async Task OpensHistory() => _history = await Changes.HistoryAsync();

	[Then(@"^it shows ""(.+)"" on ""(.+)"" at (\d\d:\d\d)$")]
	public void Shows(string kind, string deviceId, string time)
	{
		_shown.ShouldNotBeNull();
		_shown.Kind.ShouldBe(kind);
		_shown.DeviceId.ShouldBe(deviceId);
		_shown.At.ShouldBe(At(time));
	}

	[Then(@"^it shows nothing$")]
	public void ShowsNothing() => _shown.ShouldBeNull();

	[Then(@"^the history can't be shown$")]
	public void NoHistory() => _history.ShouldBeNull();

	[Then(@"^the history lists (.+)$")]
	public void Lists(string expected)
	{
		var wanted = expected
			.Replace(" and ", ", ", StringComparison.Ordinal)
			.Split(", ")
			.Select(item => item.Replace("\"", string.Empty, StringComparison.Ordinal).Replace(" on ", "/", StringComparison.Ordinal))
			.ToList();

		_history.ShouldNotBeNull();
		_history.Select(change => $"{change.Kind}/{change.DeviceId}").ToList().ShouldBe(wanted);
	}

	[Then(@"^only the change on ""(.+)"" is marked as this phone$")]
	public void MarkedAsThisPhone(string deviceId)
	{
		_history.ShouldNotBeNull();
		_history.Where(change => change.IsThisPhone).Select(change => change.DeviceId).Distinct().ShouldBe([deviceId]);
	}

	private void Record(string kind, string deviceId, string time, string actor = "member", bool? keyProved = null) =>
		world.Fellowship.DeviceChanges.Add(new DeviceChange
		{
			Id = $"e{world.Fellowship.DeviceChanges.Count + 1}",
			DeviceId = deviceId,
			Kind = kind,
			Actor = actor,
			SignInProvider = actor == "member" ? "google.com" : string.Empty,
			Platform = "android",
			At = At(time),
			KeyProved = keyProved,
		});

	private static DateTimeOffset At(string time) =>
		Day + TimeSpan.ParseExact(time, @"hh\:mm", CultureInfo.InvariantCulture);

	/// <summary>Preferences, stood in for.</summary>
	private sealed class Mark : IDeviceChangeMark
	{
		public string Value { get; set; } = string.Empty;
	}
}
