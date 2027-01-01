using TheBleedingDeacons.Intergroup.Link.Resources.Layouts;
using TheBleedingDeacons.Intergroup.Link.Services.Interfaces;

namespace TheBleedingDeacons.Intergroup.Link.Services;

/// <summary>
/// Publishes the spacing and words the pages are drawn with. See
/// <see cref="ICompactScreens"/> for what the choice means.
///
/// <para>The same way <see cref="ThemeChoice"/> publishes colours: a page
/// asks for <c>{DynamicResource PagePadding}</c>, and this writes every key
/// of <see cref="FullLayout"/> or <see cref="CompactLayout"/> into the
/// application's resources, so the open screen changes with the switch.</para>
///
/// <para>Kept in <see cref="Preferences"/>, as the style is.</para>
/// </summary>
public sealed class CompactScreens : ICompactScreens
{
	private const string PreferenceKey = "compact_screens";

	public bool Enabled
	{
		get => Preferences.Default.Get(PreferenceKey, false);
		set
		{
			Preferences.Default.Set(PreferenceKey, value);
			Apply();
		}
	}

	/// <summary>Publish the current layout. Called once from <see cref="App"/>, before the first page is built.</summary>
	public void Apply()
	{
		if (Application.Current is not { } app)
		{
			return;
		}

		ResourceDictionary layout = Enabled ? new CompactLayout() : new FullLayout();

		foreach (var (key, value) in layout)
		{
			app.Resources[key] = value;
		}
	}
}
