using System.Text.Json;
using TheBleedingDeacons.Intergroup.Link.Models;
using Xunit;

namespace TheBleedingDeacons.Intergroup.Link.Tests;

/// <summary>
/// A payload that isn't shaped the way Link expects.
///
/// <para>The sender's phone writes it, and it is read where a push arrives, which must
/// not throw. <see cref="MessageEnvelopeTests"/> covers an envelope that won't open.</para>
/// </summary>
public sealed class LinkMessagePayloadTests
{
	[Fact]
	public void AMessageWithNoUsableIdIsRefused()
	{
		// Everything downstream keys on the id: the history dedupes on it,
		// the poll pages from it, the notification is tagged with it. A
		// message with id 0 would collide with every other one.
		Assert.Null(LinkMessage.FromPayload(Payload("""{"subject":"hello"}""")));
		Assert.Null(LinkMessage.FromPayload(Payload("""{"id":0,"subject":"hello"}""")));
	}

	[Fact]
	public void AnIdSentAsAStringIsStillAnId()
	{
		// Every FCM data value is a string, so a payload arriving by push
		// can carry numbers that way. Refusing them would mean pushed
		// messages silently never storing.
		var message = LinkMessage.FromPayload(Payload("""{"id":"42","created_at":"1800000000"}"""));

		Assert.NotNull(message);
		Assert.Equal(42, message.Id);
		Assert.Equal(1800000000, message.CreatedAt);
	}

	[Theory]
	[InlineData("""{"id":7,"sender":"Dave B","sender_id":42}""", 42)]
	[InlineData("""{"id":7,"sender":"Dave B","sender_id":"42"}""", 42)]
	[InlineData("""{"id":7,"sender":"Dave B"}""", 0)]
	[InlineData("""{"id":7,"sender":"Dave B","sender_id":{"nested":true}}""", 0)]
	public void TheSenderIsReadAsAMemberIdOrZero(string json, long expected)
	{
		// What a reply is addressed back to. Absent — an admin send, or a
		// server older than the field — is 0, which addresses nobody,
		// rather than a refusal of the whole message.
		var message = LinkMessage.FromPayload(Payload(json));

		Assert.NotNull(message);
		Assert.Equal(expected, message.SenderId);
	}

	[Fact]
	public void AbsentFieldsBecomeEmptyRatherThanNull()
	{
		// The UI binds these directly; a null would render as nothing in
		// some places and throw in others.
		var message = LinkMessage.FromPayload(Payload("""{"id":7}"""));

		Assert.NotNull(message);
		Assert.Equal(string.Empty, message.Subject);
		Assert.Equal(string.Empty, message.Body);
		Assert.Equal(string.Empty, message.Sender);
		Assert.Equal(string.Empty, message.Uuid);
	}

	[Fact]
	public void AFieldOfTheWrongTypeIsTreatedAsAbsent()
	{
		// An object or an array where a string was expected is a server
		// that has changed shape. Empty is survivable; throwing on the
		// push path is not.
		var message = LinkMessage.FromPayload(Payload("""{"id":7,"subject":{"nested":true},"sender":[1,2]}"""));

		Assert.NotNull(message);
		Assert.Equal(string.Empty, message.Subject);
		Assert.Equal(string.Empty, message.Sender);
	}

	[Fact]
	public void AnUnreadMessageHasNoReadTimestampRatherThanZero()
	{
		// IsRead reads ReadAt, so a stored 0 would be indistinguishable
		// from "read at the epoch" if it were not normalised to null.
		var unread = LinkMessage.FromPayload(Payload("""{"id":7,"read_at":0}"""));
		var read = LinkMessage.FromPayload(Payload("""{"id":7,"read_at":1800000000}"""));

		Assert.NotNull(unread);
		Assert.Null(unread.ReadAt);
		Assert.False(unread.IsRead);

		Assert.NotNull(read);
		Assert.True(read.IsRead);
	}

	[Fact]
	public void TheSentTimeIsReadAsUnixSeconds()
	{
		var message = LinkMessage.FromPayload(Payload("""{"id":7,"created_at":1800000000}"""));

		Assert.NotNull(message);
		Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1800000000), message.Sent);
	}

	private static Dictionary<string, JsonElement> Payload(string json) =>
		JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json)!;
}
