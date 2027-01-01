using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using TheBleedingDeacons.Intergroup.Link.Models;
using TheBleedingDeacons.Intergroup.Link.Services;

using Xunit;

namespace TheBleedingDeacons.Intergroup.Link.Tests;

/// <summary>
/// The history file, byte for byte inside its encryption. Phones hold these files, and an
/// update that wrote or read them any other way would lose a member's messages without
/// saying so, because a file that can't be read is a phone with no messages.
/// </summary>
public sealed partial class HistoryFileFormatTests : IDisposable
{
	private const string Everything =
		"""{"clearedUpTo":3,"sentClearedUpTo":2,"polledUpTo":12,"memberId":7,"senderNames":{"8":"Sue M"},"senderNamesFetchedAt":1788000000,"messages":[{"id":12,"uuid":"","subject":"Second","body":"Two","sender":"Sue M","senderId":8,"createdAt":1788000060,"replyToId":10,"readAt":null,"isRead":false,"acknowledged":true,"sent":"2026-08-29T10:41:00+00:00"},{"id":10,"uuid":"","subject":"First","body":"One","sender":"Sue M","senderId":8,"createdAt":1788000000,"replyToId":0,"readAt":null,"isRead":false,"acknowledged":false,"sent":"2026-08-29T10:40:00+00:00"}],"sent":[{"id":11,"subject":"Answer","body":"Three","to":"Sue M","createdAt":1788000030,"replyToId":10,"recipients":2,"received":1,"read":1,"sent":"2026-08-29T10:40:30+00:00","state":0,"settled":false,"isReceived":false,"isRead":false,"summary":"Read by 1 of 2"}],"deleted":[{"id":5,"replyToId":4}]}""";

	private readonly string _path = Path.Combine(Path.GetTempPath(), "link-tests-" + Guid.NewGuid().ToString("N") + ".bin");
	private readonly byte[] _key = RandomNumberGenerator.GetBytes(32);

	public void Dispose() => File.Delete(_path);

	[Fact]
	public async Task AFullHistoryIsWrittenAsItAlwaysWas()
	{
		using var history = new JsonMessageHistory(_path, _key);

		await history.AdoptAsync(7);
		await history.SaveSentAsync(new SentMessage { Id = 2, Subject = "Old" });
		await history.SaveAsync([new LinkMessage { Id = 3, Subject = "Old" }]);
		await history.ClearAsync();
		await history.SaveAsync([new LinkMessage { Id = 5, ReplyToId = 4 }]);
		await history.DeleteAsync(5);
		await history.SaveAsync(
		[
			new LinkMessage { Id = 10, Subject = "First", Body = "One", Sender = "Sue M", SenderId = 8, CreatedAt = 1788000000 },
			new LinkMessage { Id = 12, Subject = "Second", Body = "Two", Sender = "Sue M", SenderId = 8, CreatedAt = 1788000060, ReplyToId = 10 },
		]);
		await history.MarkPolledAsync(12);
		await history.MarkAcknowledgedAsync([12]);
		await history.SaveSentAsync(new SentMessage { Id = 11, Subject = "Answer", Body = "Three", To = "Sue M", ReplyToId = 10, CreatedAt = 1788000030, Recipients = 2 });
		await history.ApplyReceiptsAsync([new MessageReceipt(11, 2, 1, 1)]);
		await history.RememberSenderNamesAsync(new Dictionary<long, string> { [8] = "Sue M" }, 1788000000);

		// Message 3 was cleared, and a poll would ask for it again, so its id is kept too.
		const string Deleted = """{"id":5,"replyToId":4}""";
		Assert.Equal(Everything.Replace(Deleted, Deleted + """,{"id":3,"replyToId":0}""", StringComparison.Ordinal), Decrypted());
	}

	[Fact]
	public async Task AFullHistoryFromAnEarlierBuildIsReadWhole()
	{
		Encrypt(Everything);
		using var history = new JsonMessageHistory(_path, _key);

		Assert.Equal([12L, 10L], (await history.AllAsync()).Select(message => message.Id));
		Assert.Equal((2, 1, 1), (await history.SentAsync()).Select(sent => (sent.Recipients, sent.Received, sent.Read)).Single());
		Assert.Equal([new DeletedMessage(5, 4)], await history.DeletedAsync());
		Assert.Equal(12, await history.PollFromAsync());
		Assert.Equal("Sue M", (await history.SenderNamesAsync()).Names[8]);

		// Written back with nothing changed, it is the same file.
		await history.RememberSenderNamesAsync(new Dictionary<long, string> { [8] = "Sue M" }, 1788000000);

		Assert.Equal(Everything, Decrypted());
	}

	[Fact]
	public async Task AnUnusedHistoryLeavesOutWhatOlderBuildsNeverWrote()
	{
		using var history = new JsonMessageHistory(_path, _key);

		await history.AdoptAsync(7);

		Assert.Equal("""{"clearedUpTo":0,"polledUpTo":0,"memberId":7,"messages":[],"sent":[],"deleted":[]}""", Decrypted());
	}

	/// <summary>Nonce, then tag, then ciphertext: AES-256-GCM, written out here rather than shared with the code under test.</summary>
	private string Decrypted()
	{
		var packed = File.ReadAllBytes(_path);
		var plain = new byte[packed.Length - 28];
		using var gcm = new AesGcm(_key, 16);
		gcm.Decrypt(packed.AsSpan(0, 12), packed.AsSpan(28), packed.AsSpan(12, 16), plain);

		// The one field that depends on where the phone is. It is worked out again on reading.
		return LocalTime().Replace(Encoding.UTF8.GetString(plain), string.Empty);
	}

	[GeneratedRegex(",\"sentLocal\":\"[^\"]*\"")]
	private static partial Regex LocalTime();

	private void Encrypt(string json)
	{
		var plain = Encoding.UTF8.GetBytes(json);
		var packed = new byte[plain.Length + 28];
		RandomNumberGenerator.Fill(packed.AsSpan(0, 12));
		using var gcm = new AesGcm(_key, 16);
		gcm.Encrypt(packed.AsSpan(0, 12), plain, packed.AsSpan(28), packed.AsSpan(12, 16));
		File.WriteAllBytes(_path, packed);
	}
}
