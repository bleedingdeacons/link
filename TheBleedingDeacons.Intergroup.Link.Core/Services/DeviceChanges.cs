using System.Globalization;
using TheBleedingDeacons.Intergroup.Link.Models;
using TheBleedingDeacons.Intergroup.Link.Services.Interfaces;

namespace TheBleedingDeacons.Intergroup.Link.Services;

/// <summary>
/// The record of changes to the member's devices, and whether one needs showing.
///
/// <para><b>Why the phone checks, and doesn't wait to be told.</b> Firebase pushes a
/// notice to the member's other phones when a phone is added, re-keyed or taken
/// over, but a push is the fast path, not the reliable one. It can be dropped, and a
/// site that had been broken into could clear this phone's push token first. So
/// every sync also reads the record, and the message list shows the newest change
/// this phone hasn't seen. The member answers it with "That was me", or contacts the
/// intergroup.</para>
///
/// <para><b>What counts as seen.</b> Everything up to this phone joining the
/// account: its own enrolment or takeover. After that, everything up to the change the
/// member last answered. Changes made to this phone itself are never news. A phone
/// enrolled before the record existed has no enrolment in it, so the first sync after
/// an update shows the newest change from another phone once.</para>
/// </summary>
public sealed class DeviceChanges
{
	private readonly IDeviceChangesClient _client;
	private readonly ISessionStore _sessions;
	private readonly IDeviceChangeMark _mark;

	public DeviceChanges(IDeviceChangesClient client, ISessionStore sessions, IDeviceChangeMark mark)
	{
		_client = client ?? throw new ArgumentNullException(nameof(client));
		_sessions = sessions ?? throw new ArgumentNullException(nameof(sessions));
		_mark = mark ?? throw new ArgumentNullException(nameof(mark));
	}

	/// <summary>
	/// The newest changes, newest first, with this phone's marked, or null when
	/// this phone isn't signed in or the record couldn't be read.
	/// </summary>
	public async Task<IReadOnlyList<DeviceChange>?> HistoryAsync(CancellationToken cancellationToken = default)
	{
		var session = await _sessions.LoadAsync().ConfigureAwait(false);
		if (session is null || !session.IsSignedIn || session.FirebaseDeviceId.Length == 0)
		{
			return null;
		}

		var changes = await _client.FetchDeviceChangesAsync(session.Token, cancellationToken).ConfigureAwait(false);

		return changes?
			.Select(change => change with { IsThisPhone = change.DeviceId == session.FirebaseDeviceId })
			.ToList();
	}

	/// <summary>
	/// The newest change that gave another phone access and that this phone hasn't
	/// seen, or null when there is none or the record couldn't be read.
	/// </summary>
	public async Task<DeviceChange?> UnseenAsync(CancellationToken cancellationToken = default) =>
		(await CheckAsync(cancellationToken).ConfigureAwait(false)).Unseen;

	/// <summary>
	/// Whether the record could be read and, if it could, the change
	/// <see cref="UnseenAsync"/> answers. A screen needs both: a record that
	/// couldn't be read is no reason to take a warning down.
	/// </summary>
	public async Task<(bool Read, DeviceChange? Unseen)> CheckAsync(CancellationToken cancellationToken = default)
	{
		var session = await _sessions.LoadAsync().ConfigureAwait(false);
		var changes = await HistoryAsync(cancellationToken).ConfigureAwait(false);

		return session is null || changes is null
			? (false, null)
			: (true, Unseen(changes, SeenUpTo(_mark.Value, session.FirebaseDeviceId)));
	}

	/// <summary>The member has seen this change, and everything before it.</summary>
	public async Task AcknowledgeAsync(DeviceChange change)
	{
		ArgumentNullException.ThrowIfNull(change);

		var session = await _sessions.LoadAsync().ConfigureAwait(false);
		if (session is null || session.FirebaseDeviceId.Length == 0)
		{
			return;
		}

		var seen = SeenUpTo(_mark.Value, session.FirebaseDeviceId);
		if (seen is null || change.At > seen)
		{
			_mark.Value = Mark(session.FirebaseDeviceId, change.At);
		}
	}

	/// <summary>
	/// The newest change in <paramref name="changes"/> (newest first) that gave another
	/// phone access, after this phone joined and after <paramref name="seenUpTo"/>.
	/// </summary>
	public static DeviceChange? Unseen(IReadOnlyList<DeviceChange> changes, DateTimeOffset? seenUpTo)
	{
		var joined = changes
			.Where(change => change.IsThisPhone && change.Kind is "enrol" or "takeOver")
			.Select(change => (DateTimeOffset?)change.At)
			.FirstOrDefault();

		var floor = Later(joined, seenUpTo);

		return changes.FirstOrDefault(change =>
			change.GivesAccess
			&& !change.IsThisPhone
			&& (floor is null || change.At > floor));
	}

	/// <summary>
	/// The mark is the device it was written on and a time. A mark from another
	/// device, left by an earlier sign-in on this phone, means nothing to this one.
	/// </summary>
	public static string Mark(string deviceId, DateTimeOffset at) =>
		deviceId + "|" + at.UtcTicks.ToString(CultureInfo.InvariantCulture);

	public static DateTimeOffset? SeenUpTo(string mark, string deviceId)
	{
		var parts = (mark ?? string.Empty).Split('|');

		return parts.Length == 2
			&& parts[0] == deviceId
			&& long.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var ticks)
			&& ticks <= DateTimeOffset.MaxValue.UtcTicks
				? new DateTimeOffset(ticks, TimeSpan.Zero)
				: null;
	}

	private static DateTimeOffset? Later(DateTimeOffset? a, DateTimeOffset? b)
	{
		if (a is null || b is null)
		{
			return a ?? b;
		}

		return a > b ? a : b;
	}
}
