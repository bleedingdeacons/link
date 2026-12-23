using System.Security.Cryptography;
using Microsoft.Extensions.DependencyInjection;
using TheBleedingDeacons.Intergroup.Link.Extensions;
using TheBleedingDeacons.Intergroup.Link.Models;
using TheBleedingDeacons.Intergroup.Link.Services;
using TheBleedingDeacons.Intergroup.Link.Services.Interfaces;

using Xunit;

namespace TheBleedingDeacons.Intergroup.Link.Tests;

/// <summary>
/// The parts screens and services take. One that isn't registered stops the app at
/// launch, and one that is a second object would write over the first's history.
/// </summary>
public sealed class ServiceCollectionExtensionsTests
{
	[Fact]
	public void EveryPartIsTheOneObjectAndTheClassesAreNotOnOffer()
	{
		using var history = new JsonMessageHistory(
			Path.Combine(Path.GetTempPath(), "link-tests-never-written.bin"),
			RandomNumberGenerator.GetBytes(32));
		using var http = new HttpClient();
		var site = new FellowshipConfiguration();
		var client = new FirebaseFellowshipClient(http, new FirebaseConfiguration(), site, new SiteClient(http, site));

		var registered = new ServiceCollection().AddFellowshipParts(client, history);

		var expected = typeof(FirebaseFellowshipClient).GetInterfaces().Select(part => (part, (object)client))
			.Concat(typeof(JsonMessageHistory).GetInterfaces().Where(part => part != typeof(IDisposable)).Select(part => (part, (object)history)))
			.OrderBy(part => part.part.Name, StringComparer.Ordinal);

		Assert.Equal(expected, registered
			.Select(service => (service.ServiceType, service.ImplementationInstance!))
			.OrderBy(part => part.ServiceType.Name, StringComparer.Ordinal));
	}
}
