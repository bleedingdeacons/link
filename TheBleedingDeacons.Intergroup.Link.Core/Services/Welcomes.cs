using System.Globalization;
using TheBleedingDeacons.Intergroup.Link.Models;
using TheBleedingDeacons.Intergroup.Link.Services.Interfaces;

namespace TheBleedingDeacons.Intergroup.Link.Services;

/// <summary>
/// Who has joined Link and is still waiting to be welcomed from this phone.
///
/// <para><b>Why the phone checks, and doesn't wait to be told.</b> Firebase pushes a
/// notice to every other live phone when a member's first phone is enrolled, but a
/// push is the fast path, not the reliable one, and iOS may not be pushed to at all.
/// So every sync also reads the record, and the message list shows a card for each
/// new member this phone hasn't cleared.</para>
///
/// <para><b>Which joins are shown.</b> Not the member's own. Not anybody who joined
/// more than <see cref="Fresh"/> ago: a welcome a month late is no welcome. Not
/// anybody who joined before this phone first looked, give or take
/// <see cref="FirstLook"/>, so a phone signing in isn't handed everybody who joined
/// this month. And not anybody the directory doesn't list, because there would be
/// no name to show and nobody to address.</para>
///
/// <para><b>What clearing means.</b> Tapping a card twice starts a welcome and clears
/// it; swiping clears it without one. Either way it is gone from this phone only.</para>
/// </summary>
public sealed class Welcomes
{
	/// <summary>How long after joining somebody is still shown as new.</summary>
	public static readonly TimeSpan Fresh = TimeSpan.FromDays(30);

	/// <summary>
	/// How far back a phone looks the first time. A day, so a join pushed just before
	/// this build's first sync is still shown.
	/// </summary>
	public static readonly TimeSpan FirstLook = TimeSpan.FromDays(1);

	/// <summary>How many cleared members the mark keeps; older ones are past <see cref="Fresh"/> anyway.</summary>
	public const int Remembered = 50;

	private readonly INewFellowsClient _joins;
	private readonly IDirectoryClient _directory;
	private readonly ISessionStore _sessions;
	private readonly IWelcomeMark _mark;
	private readonly TimeProvider _clock;

	/// <summary>
	/// Names already learned from the directory, so a card that stays up isn't a call
	/// to the intergroup's site at every sync.
	/// </summary>
	private readonly Dictionary<long, string> _names = [];

	public Welcomes(INewFellowsClient joins, IDirectoryClient directory, ISessionStore sessions, IWelcomeMark mark)
		: this(joins, directory, sessions, mark, TimeProvider.System)
	{
	}

	public Welcomes(INewFellowsClient joins, IDirectoryClient directory, ISessionStore sessions, IWelcomeMark mark, TimeProvider clock)
	{
		_joins = joins ?? throw new ArgumentNullException(nameof(joins));
		_directory = directory ?? throw new ArgumentNullException(nameof(directory));
		_sessions = sessions ?? throw new ArgumentNullException(nameof(sessions));
		_mark = mark ?? throw new ArgumentNullException(nameof(mark));
		_clock = clock ?? throw new ArgumentNullException(nameof(clock));
	}

	/// <summary>
	/// Whether the record could be read and, if it could, the cards to show, newest
	/// first. A record that couldn't be read is no reason to take cards down.
	/// </summary>
	public async Task<(bool Read, IReadOnlyList<Welcome> Cards)> CheckAsync(CancellationToken cancellationToken = default)
	{
		var session = await _sessions.LoadAsync().ConfigureAwait(false);
		if (session is null || !session.IsSignedIn || session.FirebaseDeviceId.Length == 0)
		{
			return (false, []);
		}

		var joined = await _joins.FetchNewFellowsAsync(session.Token, cancellationToken).ConfigureAwait(false);
		if (joined is null)
		{
			return (false, []);
		}

		var now = _clock.GetUtcNow();
		var state = StateFor(session.FirebaseDeviceId, now);
		var due = Due(joined, state, session.MemberId, now);

		if (due.Any(fellow => !_names.ContainsKey(fellow.MemberId)))
		{
			var directory = await _directory.FetchDirectoryAsync(session.Token, cancellationToken).ConfigureAwait(false);

			// The directory answers empty when it can't be reached. Saying nobody is
			// due would take down cards that are still up.
			if (directory.Members.Count == 0)
			{
				return (false, []);
			}

			foreach (var member in directory.Members)
			{
				_names[member.Id] = member.Name;
			}
		}

		return (true, due
			.Where(fellow => _names.ContainsKey(fellow.MemberId))
			.Select(fellow => new Welcome(fellow.MemberId, _names[fellow.MemberId], fellow.JoinedAt))
			.ToList());
	}

	/// <summary>The member is done with this card: welcomed, or swiped away.</summary>
	public async Task ClearAsync(long memberId)
	{
		var session = await _sessions.LoadAsync().ConfigureAwait(false);
		if (session is null || session.FirebaseDeviceId.Length == 0)
		{
			return;
		}

		var state = StateFor(session.FirebaseDeviceId, _clock.GetUtcNow());

		_mark.Value = (state with { Cleared = [.. state.Cleared.Where(id => id != memberId), memberId] }).ToString();
	}

	/// <summary>
	/// The joins in <paramref name="joined"/> to show, newest first: not
	/// <paramref name="self"/>, not cleared, and after both the phone's first look and
	/// <see cref="Fresh"/>.
	/// </summary>
	public static IReadOnlyList<NewFellow> Due(IEnumerable<NewFellow> joined, WelcomeState state, long self, DateTimeOffset now)
	{
		ArgumentNullException.ThrowIfNull(joined);
		ArgumentNullException.ThrowIfNull(state);

		return joined
			.Where(fellow => fellow.MemberId != self
				&& fellow.JoinedAt > state.Since
				&& fellow.JoinedAt > now - Fresh
				&& !state.Cleared.Contains(fellow.MemberId))
			.OrderByDescending(fellow => fellow.JoinedAt)
			.ToList();
	}

	/// <summary>The mark for this device, started now if it has none.</summary>
	private WelcomeState StateFor(string deviceId, DateTimeOffset now)
	{
		if (WelcomeState.Parse(_mark.Value, deviceId) is { } state)
		{
			return state;
		}

		var started = new WelcomeState(deviceId, now - FirstLook, []);
		_mark.Value = started.ToString();

		return started;
	}
}

/// <summary>
/// The welcome mark: the device it was written on, when that phone first looked,
/// and who it has cleared. A mark from another device, left by an earlier sign-in on
/// this phone, means nothing to this one.
/// </summary>
/// <param name="DeviceId">The Firebase device the mark belongs to.</param>
/// <param name="Since">Joins before this aren't shown.</param>
/// <param name="Cleared">Members whose card was cleared, oldest first.</param>
public sealed record WelcomeState(string DeviceId, DateTimeOffset Since, IReadOnlyList<long> Cleared)
{
	public static WelcomeState? Parse(string mark, string deviceId)
	{
		var parts = (mark ?? string.Empty).Split('|');

		if (parts.Length != 3
			|| parts[0] != deviceId
			|| !long.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var ticks)
			|| ticks > DateTimeOffset.MaxValue.UtcTicks)
		{
			return null;
		}

		var cleared = parts[2]
			.Split(',', StringSplitOptions.RemoveEmptyEntries)
			.Select(id => long.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out var memberId) ? memberId : 0)
			.Where(id => id > 0)
			.ToList();

		return new WelcomeState(deviceId, new DateTimeOffset(ticks, TimeSpan.Zero), cleared);
	}

	public override string ToString() =>
		DeviceId + "|"
		+ Since.UtcTicks.ToString(CultureInfo.InvariantCulture) + "|"
		+ string.Join(",", Cleared.TakeLast(Welcomes.Remembered).Select(id => id.ToString(CultureInfo.InvariantCulture)));
}
