using TheBleedingDeacons.Intergroup.Link.Services.Interfaces;

namespace TheBleedingDeacons.Intergroup.Link.Services;

/// <summary>
/// How far through the record of device changes the member has looked. See
/// <see cref="DeviceChanges"/>.
///
/// <para>Kept in <see cref="Preferences"/>, as <see cref="PullToRefresh"/> is: a
/// device id and a time, with nothing in it to protect. Somebody who could change it
/// could only hide a warning on a phone they already hold.</para>
/// </summary>
public sealed class DeviceChangeMark : IDeviceChangeMark
{
	private const string PreferenceKey = "device_changes_seen";

	public string Value
	{
		get => Preferences.Default.Get(PreferenceKey, string.Empty);
		set => Preferences.Default.Set(PreferenceKey, value);
	}
}
