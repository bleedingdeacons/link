using TheBleedingDeacons.Intergroup.Link.Services.Interfaces;
using TheBleedingDeacons.Principle;
using Xunit;

namespace TheBleedingDeacons.Intergroup.Link.Tests;

/// <summary>Reading a message out of a push.</summary>
public sealed class SealedMessageTests
{
	[Fact]
	public void APushCarriesTheMessage()
	{
		var message = SealedMessage.FromPush(Push());

		Assert.Equal(new SealedMessage { Id = 500, Envelope = new Envelope(1, "cipher", "payload"), SenderMemberId = 8 }, message);
	}

	[Fact]
	public void APushTooBigToCarryTheMessagePointsToIt()
	{
		var push = Push();
		push.Remove("c");
		push.Remove("p");

		Assert.Equal(new SealedMessage { Id = 500, Envelope = null, SenderMemberId = 8 }, SealedMessage.FromPush(push));
	}

	[Theory]
	[InlineData("v", "2")]
	[InlineData("v", null)]
	[InlineData("id", "0")]
	[InlineData("id", "-1")]
	[InlineData("id", "nonsense")]
	[InlineData("id", null)]
	[InlineData("s", "nonsense")]
	[InlineData("s", null)]
	public void AnythingElseIsNotAMessage(string field, string? value)
	{
		var push = Push();

		if (value is null)
		{
			push.Remove(field);
		}
		else
		{
			push[field] = value;
		}

		Assert.Null(SealedMessage.FromPush(push));
	}

	private static Dictionary<string, string> Push() => new(StringComparer.Ordinal)
	{
		["v"] = "1",
		["id"] = "500",
		["s"] = "8",
		["c"] = "cipher",
		["p"] = "payload",
	};
}
