using System.Text.Json;
using TheBleedingDeacons.Principle;
using TheBleedingDeacons.Principle.Keys;

namespace TheBleedingDeacons.Intergroup.Link.Models;

/// <summary>
/// A message sealed to one handset: Principle's envelope, around the JSON that
/// <see cref="LinkMessage.FromPayload"/> reads.
///
/// <para>The sender's phone seals, because the server must never see a message.
/// WordPress seals the same way for a message written in its admin.</para>
/// </summary>
public static class MessageEnvelope
{
	/// <summary>Seal a message to a device.</summary>
	/// <param name="payload">The fields <see cref="LinkMessage.FromPayload"/> reads.</param>
	/// <param name="device">The device's public key.</param>
	/// <exception cref="ArgumentException">The message is too long for anything to open.</exception>
	/// <exception cref="System.Security.Cryptography.CryptographicException">The key is not a valid one.</exception>
	public static Envelope Seal(IReadOnlyDictionary<string, object> payload, XWingPublicKey device) =>
		EnvelopeSealer.Seal(JsonSerializer.Serialize(payload), device, EnvelopePurpose.LinkMessage);

	/// <summary>
	/// Open a message, or answer null when it can't be: no keys, another handset's
	/// envelope, one altered on the way, or one with no message in it. They aren't told
	/// apart, because there is nothing different to do about them.
	/// </summary>
	public static LinkMessage? Open(Envelope? envelope, DeviceKeys? keys)
	{
		if (keys is null || EnvelopeOpener.Open(envelope, keys, EnvelopePurpose.LinkMessage) is not { } json)
		{
			return null;
		}

		try
		{
			var payload = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json);

			return payload is null ? null : LinkMessage.FromPayload(payload);
		}
		catch (JsonException)
		{
			return null;
		}
	}
}
