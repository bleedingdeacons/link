using Microsoft.Extensions.DependencyInjection;
using TheBleedingDeacons.Intergroup.Link.Services;
using TheBleedingDeacons.Intergroup.Link.Services.Interfaces;

namespace TheBleedingDeacons.Intergroup.Link.Extensions;

public static class ServiceCollectionExtensions
{
	/// <summary>
	/// Register the back end and the history as the parts screens and services take.
	///
	/// <para><b>Every part is the one object given here.</b> Two histories over one file
	/// would each have a write lock of their own, and the client holds the sign-in. The
	/// two classes themselves aren't registered, so nothing can ask for more than its
	/// part.</para>
	/// </summary>
	public static IServiceCollection AddFellowshipParts(
		this IServiceCollection services,
		FirebaseFellowshipClient client,
		JsonMessageHistory history) => services
		.AddSingleton<IEnrolmentClient>(client)
		.AddSingleton<IPasswordClient>(client)
		.AddSingleton<IInboxClient>(client)
		.AddSingleton<IOutboxClient>(client)
		.AddSingleton<IDirectoryClient>(client)
		.AddSingleton<IDeviceChangesClient>(client)
		.AddSingleton<INewFellowsClient>(client)
		.AddSingleton<ISessionProof>(client)
		.AddSingleton<IMessageReader>(history)
		.AddSingleton<IMessageStore>(history)
		.AddSingleton<IMessageRemoval>(history)
		.AddSingleton<IHistoryOwner>(history)
		.AddSingleton<ISenderNameStore>(history)
		.AddSingleton<IHistoryBackup>(history);
}
