using TheBleedingDeacons.Intergroup.Link.Models;

namespace TheBleedingDeacons.Intergroup.Link.Services.Interfaces;

/// <summary>The record of changes to this member's phones.</summary>
public interface IDeviceChangesClient
{
	/// <summary>
	/// The newest changes to this member's devices, newest first, or null when
	/// they could not be asked for. See <see cref="DeviceChange"/>.
	/// </summary>
	Task<IReadOnlyList<DeviceChange>?> FetchDeviceChangesAsync(string token, CancellationToken cancellationToken = default);
}
