namespace TheBleedingDeacons.Intergroup.Link.Services.Interfaces;

/// <summary>Proving this phone to the intergroup's other plugins, such as Freedom.</summary>
public interface ISessionProof
{
	/// <summary>
	/// A short-lived token proving this device to the intergroup's own plugins, or empty
	/// when one can't be had. Never the long-lived token this phone keeps.
	/// </summary>
	Task<string> SessionProofAsync(string token, CancellationToken cancellationToken = default);
}
