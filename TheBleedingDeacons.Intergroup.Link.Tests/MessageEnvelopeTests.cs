using TheBleedingDeacons.Intergroup.Link.Models;
using TheBleedingDeacons.Principle;
using TheBleedingDeacons.Principle.Keys;
using Xunit;

namespace TheBleedingDeacons.Intergroup.Link.Tests;

/// <summary>
/// What opens, and what doesn't.
///
/// <para>The refusals matter most. This runs where a push arrives, and throwing there
/// kills the process that was started to deliver the message.</para>
/// </summary>
public sealed class MessageEnvelopeTests
{
	[Fact]
	public void ItOpensWhatWasSealedToThisPhone()
	{
		var sealed_ = Sealing.Seal();

		var message = MessageEnvelope.Open(sealed_.Envelope, sealed_.Keys);

		Assert.NotNull(message);
		Assert.Equal(Sealing.ExpectedId, message.Id);
		Assert.Equal(Sealing.ExpectedUuid, message.Uuid);
		Assert.Equal(Sealing.ExpectedSubject, message.Subject);
		Assert.Equal(Sealing.ExpectedSender, message.Sender);
		Assert.Equal(Sealing.ExpectedSenderId, message.SenderId);
		Assert.Equal(Sealing.ExpectedCreatedAt, message.CreatedAt);
		Assert.Contains("14th", message.Body, StringComparison.Ordinal);
		Assert.False(message.IsRead);
	}

	[Fact]
	public void AnotherPhonesKeysDoNotOpenIt() =>
		Assert.Null(MessageEnvelope.Open(Sealing.Seal().Envelope, Sealing.NewKeys()));

	[Fact]
	public void APhoneWithNoKeysOpensNothing() =>
		Assert.Null(MessageEnvelope.Open(Sealing.Seal().Envelope, keys: null));

	[Fact]
	public void NothingToOpenIsNothingOpened() =>
		Assert.Null(MessageEnvelope.Open(envelope: null, Sealing.NewKeys()));

	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public void OneAlteredOnTheWayDoesNotOpen(bool payload)
	{
		var sealed_ = Sealing.Seal();

		Assert.Null(MessageEnvelope.Open(Sealing.Tampered(sealed_.Envelope, payload), sealed_.Keys));
	}

	[Theory]
	[InlineData("", "")]
	[InlineData("not base64!", "also not base64!")]
	[InlineData("AQID", "AQID")]
	public void RubbishDoesNotOpen(string ciphertext, string payload) =>
		Assert.Null(MessageEnvelope.Open(new Envelope(Envelope.Version, ciphertext, payload), Sealing.NewKeys()));

	[Theory]
	[InlineData(0)]
	[InlineData(2)]
	public void AnotherFormatDoesNotOpen(int version)
	{
		var sealed_ = Sealing.Seal();

		Assert.Null(MessageEnvelope.Open(sealed_.Envelope with { V = version }, sealed_.Keys));
	}

	[Fact]
	public void SomethingSealedForAnotherUseDoesNotOpen()
	{
		var keys = Sealing.NewKeys();

		Assert.NotNull(MessageEnvelope.Open(Sealing.SealText(keys, """{"id":7}"""), keys));
		Assert.Null(MessageEnvelope.Open(Sealing.SealText(keys, """{"id":7}""", EnvelopePurpose.FreedomValue), keys));
	}

	[Theory]
	[InlineData("not json")]
	[InlineData("null")]
	[InlineData("[1,2,3]")]
	[InlineData("""{"subject":"no id"}""")]
	public void SomethingSealedThatIsNotAMessageDoesNotOpen(string text)
	{
		var keys = Sealing.NewKeys();

		Assert.Null(MessageEnvelope.Open(Sealing.SealText(keys, text), keys));
	}

	[Fact]
	public void SealingTwiceSharesNothing()
	{
		var keys = Sealing.NewKeys();

		var first = Sealing.SealTo(keys, Sealing.Payload());
		var second = Sealing.SealTo(keys, Sealing.Payload());

		Assert.NotEqual(first.C, second.C);
		Assert.NotEqual(first.P, second.P);
	}

	[Fact]
	public void SavedKeysStillOpenIt()
	{
		var sealed_ = Sealing.Seal();

		Assert.NotNull(MessageEnvelope.Open(sealed_.Envelope, DeviceKeys.Import(sealed_.Keys.Export())));
	}
}
