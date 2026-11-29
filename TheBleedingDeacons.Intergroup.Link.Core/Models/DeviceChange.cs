using System.Globalization;

namespace TheBleedingDeacons.Intergroup.Link.Models;

/// <summary>
/// One change to the member's devices, as Firebase recorded it in <c>deviceEvents</c>.
///
/// <para><b>Why a phone reads this.</b> The intergroup's site decides who a member
/// is, so a site that had been broken into could add a phone as any member and
/// receive their messages from then on. That can't be prevented from here, so it is
/// made visible: every change is recorded, the member's phones may read their own
/// member's record, and Link shows the member a phone they didn't add.</para>
///
/// <para>An entry holds ids and what happened, never a name or an address.</para>
/// </summary>
public sealed record DeviceChange
{
	/// <summary>The entry's document id, which a notice names.</summary>
	public string Id { get; init; } = string.Empty;

	/// <summary>The Firebase device the change was made to.</summary>
	public string DeviceId { get; init; } = string.Empty;

	/// <summary>
	/// <c>enrol</c>, <c>replaceKey</c>, <c>takeOver</c>, <c>signOut</c>,
	/// <c>adminRevoke</c>, <c>adminRemove</c> or <c>adminRevokeMember</c>.
	/// Kept as the server's word, so a kind this build doesn't know still shows.
	/// </summary>
	public string Kind { get; init; } = string.Empty;

	/// <summary><c>member</c>, <c>device</c> or <c>site</c>.</summary>
	public string Actor { get; init; } = string.Empty;

	/// <summary><c>google.com</c>, <c>apple.com</c>, <c>custom</c>, or empty.</summary>
	public string SignInProvider { get; init; } = string.Empty;

	/// <summary><c>android</c>, <c>ios</c>, or empty.</summary>
	public string Platform { get; init; } = string.Empty;

	public DateTimeOffset At { get; init; }

	/// <summary>For a takeover, whether the new phone proved it held the private key; otherwise null.</summary>
	public bool? KeyProved { get; init; }

	/// <summary>Whether the change was made to the phone reading it. Set by <c>DeviceChanges</c>.</summary>
	public bool IsThisPhone { get; init; }

	/// <summary>
	/// Whether this change gave a phone a key that will receive the member's
	/// messages. These are the ones the member is told about.
	/// </summary>
	public bool GivesAccess => Kind is "enrol" or "replaceKey" or "takeOver";

	/// <summary>What happened, in a few words: "Phone added".</summary>
	public string Headline => Kind switch
	{
		"enrol" => "Phone added",
		"replaceKey" => "Phone given a new key",
		"takeOver" => "Moved to another phone",
		"signOut" => "Phone signed out",
		"adminRevoke" => "Phone signed out by the intergroup",
		"adminRemove" => "Phone removed by the intergroup",
		"adminRevokeMember" => "Phones signed out by the intergroup",
		_ => "Phone changed",
	};

	/// <summary>
	/// The rest of the line: the kind of phone, how it was proved, and anything that
	/// stands out. "Android · signed in with Google".
	/// </summary>
	public string Detail
	{
		get
		{
			var parts = new List<string>();

			var platform = Platform switch
			{
				"android" => "Android",
				"ios" => "iPhone",
				_ => string.Empty,
			};

			if (platform.Length > 0)
			{
				parts.Add(platform);
			}

			if (Actor == "site")
			{
				parts.Add("by the intergroup");
			}
			else if (Actor == "member")
			{
				parts.Add(SignInProvider switch
				{
					"google.com" => "signed in with Google",
					"apple.com" => "signed in with Apple",
					"custom" => "signed in with a password",
					_ => "signed in",
				});
			}

			if (KeyProved == false)
			{
				parts.Add("key not proved");
			}

			return string.Join(" · ", parts);
		}
	}

	/// <summary>When, in the phone's own time and language: "28 Nov 2026, 22:24".</summary>
	public string When(TimeZoneInfo zone, CultureInfo culture)
	{
		ArgumentNullException.ThrowIfNull(zone);

		var local = TimeZoneInfo.ConvertTime(At, zone);

		return local.ToString("d MMM yyyy, HH:mm", culture);
	}

	/// <summary>
	/// What the banner on the message list says about a change the member should
	/// check: "A new phone was added to your account on 28 Nov 2026 at 22:24. If this
	/// wasn't you, contact the intergroup."
	/// </summary>
	public string Warning(TimeZoneInfo zone, CultureInfo culture)
	{
		ArgumentNullException.ThrowIfNull(zone);

		var local = TimeZoneInfo.ConvertTime(At, zone);
		var on = local.ToString("d MMM yyyy", culture) + " at " + local.ToString("HH:mm", culture);

		var what = Kind switch
		{
			"replaceKey" => "A phone on your account was given a new key",
			"takeOver" => "Your account was moved to another phone",
			_ => "A new phone was added to your account",
		};

		return $"{what} on {on}. If this wasn't you, contact the intergroup.";
	}
}

/// <summary>
/// A pushed notice that the member's devices changed.
///
/// <para>It says that something happened and nothing else: the kind and the
/// entry's id. Nothing in it is sealed, because nothing in it needs to be. The
/// phone reads the entry itself, over its own signed-in connection.</para>
/// </summary>
/// <param name="EventId">The <c>deviceEvents</c> entry it is about.</param>
/// <param name="Kind">The entry's kind, as <see cref="DeviceChange.Kind"/>.</param>
public sealed record DeviceNotice(string EventId, string Kind)
{
	/// <summary>
	/// The notice in a push's data, or null when the push is something else: a
	/// message, or a notice of a kind this build doesn't tell the member about.
	/// </summary>
	public static DeviceNotice? FromPush(IReadOnlyDictionary<string, string> data)
	{
		ArgumentNullException.ThrowIfNull(data);

		if (!data.TryGetValue("t", out var type) || type != "device")
		{
			return null;
		}

		data.TryGetValue("e", out var eventId);
		data.TryGetValue("kind", out var kind);

		var notice = new DeviceNotice(eventId ?? string.Empty, kind ?? string.Empty);

		return notice.EventId.Length > 0 && new DeviceChange { Kind = notice.Kind }.GivesAccess ? notice : null;
	}

	/// <summary>
	/// What the notification says. Safe on a lock screen: it names no one, and says
	/// only what happened to the account whose phone it is.
	/// </summary>
	public string Text => Kind switch
	{
		"replaceKey" => "A phone on your Link account was given a new key. If this wasn't you, contact the intergroup.",
		"takeOver" => "Your Link account was moved to another phone. If this wasn't you, contact the intergroup.",
		_ => "A new phone was added to your Link account. If this wasn't you, contact the intergroup.",
	};

	/// <summary>
	/// A number to key the notification on, the same for the same entry, so a
	/// notice pushed twice replaces itself.
	/// </summary>
	public int NotificationId
	{
		get
		{
			// A stable hash: string.GetHashCode changes from one process to the next.
			var hash = 17;

			foreach (var c in EventId)
			{
				hash = unchecked((hash * 31) + c);
			}

			return hash & int.MaxValue;
		}
	}
}
