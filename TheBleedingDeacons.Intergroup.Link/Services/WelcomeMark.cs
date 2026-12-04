using TheBleedingDeacons.Intergroup.Link.Services.Interfaces;

namespace TheBleedingDeacons.Intergroup.Link.Services;

/// <summary>
/// Which welcome cards the member has cleared. See <see cref="Welcomes"/>.
///
/// <para>Kept in <see cref="Preferences"/>, as <see cref="DeviceChangeMark"/> is: a
/// device id, a time and some member ids, with nothing in it to protect.</para>
/// </summary>
public sealed class WelcomeMark : IWelcomeMark
{
	private const string PreferenceKey = "welcomes_cleared";

	public string Value
	{
		get => Preferences.Default.Get(PreferenceKey, string.Empty);
		set => Preferences.Default.Set(PreferenceKey, value);
	}
}
