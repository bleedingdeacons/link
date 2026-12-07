using TheBleedingDeacons.Intergroup.Link.Models;
using TheBleedingDeacons.Intergroup.Link.Services.Interfaces;
using TheBleedingDeacons.Principle;
using TheBleedingDeacons.Principle.Keys;

namespace TheBleedingDeacons.Intergroup.Link.Tests;

/// <summary>
/// Messages sealed for a test, and the keys that open them.
///
/// <para>Sealed with Principle, which is what Fellowship and Link both seal with. Its own
/// test vectors are what hold its PHP and C# to the same format.</para>
/// </summary>
internal static class Sealing
{
	/// <summary>The message id <see cref="Payload"/> carries.</summary>
	public const long ExpectedId = 4242;

	/// <summary>The member <see cref="Payload"/> says it is from.</summary>
	public const long ExpectedSenderId = 8;

	public const string ExpectedSubject = "Intergroup meeting moved";

	public const string ExpectedSender = "Dave B";

	public const string ExpectedUuid = "123e4567-e89b-12d3-a456-426614174000";

	public const long ExpectedCreatedAt = 1788000000;

	/// <summary>An envelope and the keys that open it.</summary>
	internal sealed record Sealed(Envelope Envelope, DeviceKeys Keys)
	{
		/// <summary>The envelope in the shape the client hands back.</summary>
		public SealedMessage Message(long id = ExpectedId, long sender = ExpectedSenderId) =>
			new() { Id = id, Envelope = Envelope, SenderMemberId = sender };

		/// <summary>The same, as a push that is too big to carry it.</summary>
		public static SealedMessage Pointer(long id = ExpectedId, long sender = ExpectedSenderId) =>
			new() { Id = id, Envelope = null, SenderMemberId = sender };
	}

	/// <summary>The payload Fellowship actually sends, so tests assert on real field names.</summary>
	public static Dictionary<string, object> Payload(long id = ExpectedId, long sender = ExpectedSenderId) => new(StringComparer.Ordinal)
	{
		["id"] = id,
		["uuid"] = ExpectedUuid,
		["subject"] = ExpectedSubject,
		["body"] = "September intergroup is now the 14th, same room.",
		["sender"] = ExpectedSender,
		["sender_id"] = sender,
		["created_at"] = ExpectedCreatedAt,
		["reply_to"] = 0,
	};

	/// <summary>A phone's keys.</summary>
	public static DeviceKeys NewKeys() => DeviceKeys.Generate(signing: true);

	/// <summary>Seal to new keys.</summary>
	public static Sealed Seal(Dictionary<string, object>? payload = null)
	{
		var keys = NewKeys();

		return new Sealed(SealTo(keys, payload ?? Payload()), keys);
	}

	/// <summary>Seal to keys the caller already holds.</summary>
	public static Envelope SealTo(DeviceKeys keys, Dictionary<string, object> payload) =>
		MessageEnvelope.Seal(payload, PublicKeyOf(keys));

	/// <summary>Seal any text at all, for any purpose, as somebody with the public key could.</summary>
	public static Envelope SealText(DeviceKeys keys, string text, string purpose = EnvelopePurpose.LinkMessage) =>
		EnvelopeSealer.Seal(text, PublicKeyOf(keys), purpose);

	/// <summary>The envelope with one byte of its ciphertext or payload changed.</summary>
	public static Envelope Tampered(Envelope envelope, bool payload)
	{
		var bytes = Convert.FromBase64String(payload ? envelope.P : envelope.C);
		bytes[^1] ^= 0xFF;
		var changed = Convert.ToBase64String(bytes);

		return payload ? envelope with { P = changed } : envelope with { C = changed };
	}

	/// <summary>A phone's key store, in memory.</summary>
	/// <param name="keys">What it holds, or null for a phone with none.</param>
	public static DeviceKeyStore Store(DeviceKeys? keys)
	{
		var vault = new MemoryVault();

		if (keys is not null)
		{
			vault.Held["keys"] = keys.Export();
		}

		return new DeviceKeyStore(vault, "keys", signing: true);
	}

	private static XWingPublicKey PublicKeyOf(DeviceKeys keys) =>
		XWingPublicKey.TryParse(keys.KemPublicKey, out var key) ? key : throw new InvalidOperationException("Not a key.");

	private sealed class MemoryVault : ISecretVault
	{
		public Dictionary<string, string> Held { get; } = new(StringComparer.Ordinal);

		public Task<string?> GetAsync(string name) => Task.FromResult(Held.GetValueOrDefault(name));

		public Task SetAsync(string name, string value)
		{
			Held[name] = value;

			return Task.CompletedTask;
		}

		public Task RemoveAsync(string name)
		{
			Held.Remove(name);

			return Task.CompletedTask;
		}
	}
}
