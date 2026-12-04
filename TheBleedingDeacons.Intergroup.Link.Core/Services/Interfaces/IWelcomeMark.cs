namespace TheBleedingDeacons.Intergroup.Link.Services.Interfaces;

/// <summary>
/// Which welcome cards the member has cleared, on this phone. Persisted; see
/// <c>Welcomes</c> for what it holds.
/// </summary>
public interface IWelcomeMark
{
	/// <summary>The mark as <c>Welcomes</c> wrote it, or empty when there is none.</summary>
	string Value { get; set; }
}
