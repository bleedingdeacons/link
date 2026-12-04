using System.Globalization;

namespace TheBleedingDeacons.Intergroup.Link.Models;

/// <summary>
/// A member who has joined Link, as Firebase recorded it in <c>fellows</c>.
///
/// <para>Joining is a member's first phone. The entry holds their opaque member id
/// and when, never a name: the phone names them from its own directory.</para>
/// </summary>
/// <param name="MemberId">The member, as the directory lists them.</param>
/// <param name="JoinedAt">When their first phone was enrolled.</param>
public sealed record NewFellow(long MemberId, DateTimeOffset JoinedAt);

/// <summary>
/// A card on the message list saying somebody joined: tapped twice it starts a
/// welcome to them, swiped either way it goes. See <c>Welcomes</c>.
/// </summary>
/// <param name="MemberId">Who joined, for addressing the welcome.</param>
/// <param name="Name">What the directory calls them.</param>
/// <param name="JoinedAt">When they joined.</param>
public sealed record Welcome(long MemberId, string Name, DateTimeOffset JoinedAt)
{
	/// <summary>"Sue B has joined Link."</summary>
	public string Text => $"{Name} has joined Link.";

	/// <summary>The line under it, saying what the card does.</summary>
	public static string Hint => "Tap twice to welcome them, or swipe to clear.";

	/// <summary>
	/// What a welcome starts out saying. Prefilled, not sent: the member can change
	/// it or write their own.
	/// </summary>
	public string Body => $"Welcome to Link, {FirstName}!";

	/// <summary>The subject a welcome starts out with.</summary>
	public static string Subject => "Welcome";

	/// <summary>The first word of the name, which is how an intergroup's directory starts each one.</summary>
	public string FirstName
	{
		get
		{
			var name = Name.Trim();
			var space = name.IndexOf(' ', StringComparison.Ordinal);

			return space > 0 ? name[..space] : name;
		}
	}
}

/// <summary>
/// A pushed notice that somebody joined Link.
///
/// <para>It holds the member id and nothing else. Nothing in it is sealed, because
/// nothing in it needs to be: the directory already hands every member these ids.</para>
/// </summary>
/// <param name="MemberId">Who joined.</param>
public sealed record JoinNotice(long MemberId)
{
	/// <summary>The notice in a push's data, or null when the push is something else.</summary>
	public static JoinNotice? FromPush(IReadOnlyDictionary<string, string> data)
	{
		ArgumentNullException.ThrowIfNull(data);

		return data.TryGetValue("t", out var type)
			&& type == "joined"
			&& data.TryGetValue("m", out var member)
			&& long.TryParse(member, NumberStyles.None, CultureInfo.InvariantCulture, out var memberId)
			&& memberId > 0
				? new JoinNotice(memberId)
				: null;
	}

	/// <summary>
	/// What the notification says: their name when this phone already knows it, and
	/// otherwise only that somebody joined. They're new, so it often won't; the card
	/// on the message list names them once the directory has been asked.
	/// </summary>
	public static string Text(string? name) =>
		string.IsNullOrWhiteSpace(name)
			? "Somebody new has joined Link. Open Link to welcome them."
			: $"{name.Trim()} has joined Link. Open Link to welcome them.";

	/// <summary>
	/// A number to key the notification on, the same for the same member, so a notice
	/// pushed twice replaces itself. Negative, so it can't collide with a message's.
	/// </summary>
	public int NotificationId => -(int)((MemberId % (int.MaxValue - 1)) + 1);
}

/// <summary>
/// A notice was pushed that somebody joined. Sent through <c>WeakReferenceMessenger</c>
/// by the push handlers, as <see cref="DeviceChangeReported"/> is, so a message list
/// that is open shows the card straight away instead of at its next sync.
/// </summary>
public sealed record FellowJoined(JoinNotice Notice);
