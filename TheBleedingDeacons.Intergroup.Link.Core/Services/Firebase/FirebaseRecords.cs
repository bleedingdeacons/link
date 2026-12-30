using TheBleedingDeacons.Intergroup.Link.Models;
using TheBleedingDeacons.Intergroup.Link.Services.Interfaces;

namespace TheBleedingDeacons.Intergroup.Link.Services;

/// <summary>
/// The two records a phone reads at each sync: changes to this member's phones, and who
/// has joined.
/// </summary>
internal sealed class FirebaseRecords(FirebaseRequests requests) : IDeviceChangesClient, INewFellowsClient
{
	/// <summary>How many changes a phone reads at once: plenty for a member's year.</summary>
	internal const int DeviceChangesPageSize = 50;

	/// <summary>How many joins a phone reads at once: far more than join in <see cref="Welcomes.Fresh"/>.</summary>
	internal const int NewFellowsPageSize = 20;

	private readonly FirebaseRequests _requests = requests;
	private readonly FirebaseIdentity _identity = requests.Identity;
	private readonly FirebaseConfiguration _firebase = requests.Configuration;

	/// <summary>
	/// The newest changes to this member's devices, newest first.
	///
	/// <para>The rules let a live device read its own member's entries and no one
	/// else's, and a list has to ask for that member, so the member id comes from this
	/// device's own token. The query uses the index Fellowship's Functions declare on
	/// <c>memberId</c> and <c>at</c>.</para>
	/// </summary>
	public async Task<IReadOnlyList<DeviceChange>?> FetchDeviceChangesAsync(string token, CancellationToken cancellationToken = default)
	{
		var (user, _) = await _identity.CurrentAsync(token, cancellationToken).ConfigureAwait(false);
		if (user is null)
		{
			return null;
		}

		var (rows, _) = await _requests.QueryAsync(
			$"{_firebase.Documents}:runQuery",
			user,
			DeviceChangesQuery(user.MemberId),
			cancellationToken).ConfigureAwait(false);

		if (rows is null)
		{
			return null;
		}

		return rows.Select(fields => new DeviceChange
		{
			Id = FirestoreValue.NameOf(fields),
			DeviceId = FirestoreValue.Text(fields, "deviceId"),
			Kind = FirestoreValue.Text(fields, "kind"),
			Actor = FirestoreValue.Text(fields, "actor"),
			SignInProvider = FirestoreValue.Text(fields, "signInProvider"),
			Platform = FirestoreValue.Text(fields, "platform"),
			At = FirestoreValue.Timestamp(fields, "at"),
			KeyProved = FirestoreValue.Boolean(fields, "keyProved"),
		}).ToList();
	}

	/// <summary>
	/// Who joined Link most recently and is to be welcomed, newest first.
	///
	/// <para>Every live device may read the record. It holds member ids and times,
	/// never a name; <see cref="Welcomes"/> names them from the directory. The query
	/// uses the index Fellowship's Functions declare on <c>welcome</c> and
	/// <c>joinedAt</c>.</para>
	/// </summary>
	public async Task<IReadOnlyList<NewFellow>?> FetchNewFellowsAsync(string token, CancellationToken cancellationToken = default)
	{
		var (user, _) = await _identity.CurrentAsync(token, cancellationToken).ConfigureAwait(false);
		if (user is null)
		{
			return null;
		}

		var (rows, _) = await _requests.QueryAsync(
			$"{_firebase.Documents}:runQuery",
			user,
			NewFellowsQuery(),
			cancellationToken).ConfigureAwait(false);

		return rows?
			.Select(fields => new NewFellow(FirestoreValue.Integer(fields, "memberId"), FirestoreValue.Timestamp(fields, "joinedAt")))
			.Where(fellow => fellow.MemberId > 0 && fellow.JoinedAt > DateTimeOffset.MinValue)
			.ToList();
	}

	/// <summary>This member's device changes, newest first.</summary>
	private static Dictionary<string, object> DeviceChangesQuery(long memberId) => new(StringComparer.Ordinal)
	{
		["from"] = new[] { new Dictionary<string, object>(StringComparer.Ordinal) { ["collectionId"] = "deviceEvents" } },
		["where"] = FirestoreValue.Filter("memberId", "EQUAL", FirestoreValue.Integer(memberId)),
		["orderBy"] = new[] { FirestoreValue.Descending("at") },
		["limit"] = DeviceChangesPageSize,
	};

	/// <summary>The newest joins to be welcomed, newest first.</summary>
	private static Dictionary<string, object> NewFellowsQuery() => new(StringComparer.Ordinal)
	{
		["from"] = new[] { new Dictionary<string, object>(StringComparer.Ordinal) { ["collectionId"] = "fellows" } },
		["where"] = FirestoreValue.Filter("welcome", "EQUAL", FirestoreValue.Flag(true)),
		["orderBy"] = new[] { FirestoreValue.Descending("joinedAt") },
		["limit"] = NewFellowsPageSize,
	};
}
