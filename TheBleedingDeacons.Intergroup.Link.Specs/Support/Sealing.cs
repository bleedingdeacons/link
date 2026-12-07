using System.Text.Json;
using TheBleedingDeacons.Intergroup.Link.Services.Interfaces;
using TheBleedingDeacons.Principle;

namespace TheBleedingDeacons.Intergroup.Link.Specs.Support;

/// <summary>The server's side of a message, so a scenario can send one.</summary>
public static class Sealing
{
	/// <summary>The member every message here is from.</summary>
	public const long SenderId = 8;

	/// <summary>What is sealed: the whole message, inside the one envelope.</summary>
	public static Dictionary<string, object> Payload(long id) =>
		new(StringComparer.Ordinal)
		{
			["id"] = id,
			["uuid"] = $"message-{id}",
			["subject"] = "Intergroup meeting moved",
			["body"] = "September intergroup is now the 14th, same room.",
			["sender"] = "Dave B",
			["sender_id"] = SenderId,
			["created_at"] = 1788000000L,
			["reply_to"] = 0,
			["read_at"] = 0,
		};

	/// <summary>One message sealed to a phone, as the client hands it on.</summary>
	public static SealedMessage Seal(long id, IDictionary<string, object> payload, string publicKey)
	{
		ArgumentNullException.ThrowIfNull(payload);

		if (!XWingPublicKey.TryParse(publicKey, out var key))
		{
			throw new ArgumentException("That isn't a public key.", nameof(publicKey));
		}

		return new SealedMessage
		{
			Id = id,
			Envelope = EnvelopeSealer.Seal(JsonSerializer.Serialize(payload), key, EnvelopePurpose.LinkMessage),
			SenderMemberId = SenderId,
		};
	}

	/// <summary>The same message with one byte of its payload altered.</summary>
	public static SealedMessage Tamper(SealedMessage message)
	{
		ArgumentNullException.ThrowIfNull(message);

		var envelope = message.Envelope ?? throw new ArgumentException("There is nothing to alter.", nameof(message));
		var packed = Convert.FromBase64String(envelope.P);
		packed[^1] ^= 0xFF;

		return message with { Envelope = envelope with { P = Convert.ToBase64String(packed) } };
	}
}
