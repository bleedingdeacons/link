namespace TheBleedingDeacons.Intergroup.Link.Services.Interfaces;

/// <summary>
/// Everything Link asks of its back end.
///
/// <para>For whatever builds the client, and for a test's stand-in for it. A screen or a
/// service takes the part it uses instead, so that what it can ask for says what it
/// does.</para>
/// </summary>
public interface IFellowshipClient :
	IEnrolmentClient,
	IPasswordClient,
	IInboxClient,
	IOutboxClient,
	IDirectoryClient,
	IDeviceChangesClient,
	INewFellowsClient,
	ISessionProof
{
}
