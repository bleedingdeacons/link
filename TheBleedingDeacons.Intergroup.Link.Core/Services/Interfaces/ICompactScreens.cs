namespace TheBleedingDeacons.Intergroup.Link.Services.Interfaces;

/// <summary>
/// Whether the screens are drawn compact: closer together, with fewer and
/// shorter words.
///
/// <para><b>Off unless turned on</b>, so an upgrade changes nothing until
/// somebody chooses. It changes spacing and wording, and not what a member
/// can do. Text stays the size it was, but for a conversation's heading, and
/// every button stays big enough to hit.</para>
///
/// <para>The member's own choice, on this handset, like
/// <see cref="IThemeChoice"/>.</para>
/// </summary>
public interface ICompactScreens
{
	/// <summary>Whether it is on. Persisted, and open screens change as soon as it is set.</summary>
	bool Enabled { get; set; }
}

/// <summary>For words that are chosen in code. A page's own are in its layout: see Resources/Layouts.</summary>
public static class CompactWording
{
	/// <summary>The short way of saying something while the screens are compact, and the full way otherwise.</summary>
	public static string Say(this ICompactScreens screens, string full, string brief)
	{
		ArgumentNullException.ThrowIfNull(screens);

		return screens.Enabled ? brief : full;
	}
}
