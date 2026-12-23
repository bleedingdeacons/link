using TheBleedingDeacons.Intergroup.Link.Models;
using TheBleedingDeacons.Intergroup.Link.Services;

using Xunit;

namespace TheBleedingDeacons.Intergroup.Link.Tests;

/// <summary>
/// What the rules promise whoever applies them. What each one does to a member's messages
/// is tested through the file, in <see cref="JsonMessageHistoryTests"/>.
/// </summary>
public sealed class HeldHistoryTests
{
	private static readonly Dictionary<string, Func<HeldHistory, HeldHistory>> NothingToDo = new(StringComparer.Ordinal)
	{
		["a poll that got no further"] = held => held.PolledTo(4),
		["a message already read"] = held => held.WithRead(1, 99),
		["a message not held is read"] = held => held.WithRead(9, 99),
		["one already acknowledged, and one not held"] = held => held.WithAcknowledged([1, 9]),
		["counts already known"] = held => held.WithReceipts([new MessageReceipt(3, 2, 1, 0)], out _),
		["a message not held is deleted"] = held => held.Without(9),
		["the same member signs in"] = held => held.AdoptedBy(7),
	};

	private static readonly Dictionary<string, Func<HeldHistory, HeldHistory>> SomethingToDo = new(StringComparer.Ordinal)
	{
		["messages arrive"] = held => held.WithMessages([new LinkMessage { Id = 6 }]),
		["a poll gets further"] = held => held.PolledTo(5),
		["a message is read"] = held => held.WithRead(2, 99),
		["a message is acknowledged"] = held => held.WithAcknowledged([2]),
		["a message is sent"] = held => held.WithSent(new SentMessage { Id = 8 }),
		["counts rise"] = held => held.WithReceipts([new MessageReceipt(3, 2, 2, 2)], out _),
		["a message is deleted"] = held => held.Without(1),
		["the history is cleared"] = held => held.Cleared(),
		["somebody else signs in"] = held => held.AdoptedBy(8),
		["names are learned"] = held => held.WithSenderNames(new Dictionary<long, string> { [9] = "Pat R" }, 2),
	};

	public static TheoryData<string> Unchanging => [.. NothingToDo.Keys];

	public static TheoryData<string> Changing => [.. SomethingToDo.Keys];

	[Theory]
	[MemberData(nameof(Unchanging))]
	public void ARuleWithNothingToDoAnswersTheSameObjectSoNothingIsWritten(string rule)
	{
		var held = Held();

		Assert.Same(held, NothingToDo[rule](held));
	}

	[Theory]
	[MemberData(nameof(Changing))]
	public void ARuleAnswersTheNextHistoryAndLeavesThisOneAlone(string rule)
	{
		var held = Held();

		Assert.NotSame(held, SomethingToDo[rule](held));
		Assert.Equivalent(Held(), held, strict: true);
	}

	private static HeldHistory Held() => new(
		new Dictionary<long, LinkMessage>
		{
			[1] = new() { Id = 1, ReadAt = 5, Acknowledged = true },
			[2] = new() { Id = 2 },
		},
		0,
		7)
	{
		PolledUpTo = 4,
		Sent = new Dictionary<long, SentMessage> { [3] = new() { Id = 3, Recipients = 2, Received = 1 } },
		Deleted = new Dictionary<long, long> { [4] = 0 },
		SenderNames = new Dictionary<long, string> { [8] = "Sue M" },
		SenderNamesFetchedAt = 1,
	};
}
