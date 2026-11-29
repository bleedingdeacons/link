namespace TheBleedingDeacons.Intergroup.Link.Services.Interfaces;

/// <summary>
/// How far through the record of device changes the member has looked, on this
/// phone. Persisted; see <c>DeviceChanges</c> for what it holds.
/// </summary>
public interface IDeviceChangeMark
{
	/// <summary>The mark as <c>DeviceChanges</c> wrote it, or empty when there is none.</summary>
	string Value { get; set; }
}
