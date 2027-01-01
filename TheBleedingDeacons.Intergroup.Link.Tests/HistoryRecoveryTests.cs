using System.Security.Cryptography;
using TheBleedingDeacons.Intergroup.Link.Models;
using TheBleedingDeacons.Intergroup.Link.Services;

using Xunit;

namespace TheBleedingDeacons.Intergroup.Link.Tests;

/// <summary>
/// What the encrypted history does when the file on disk is not what it
/// expects.
///
/// <para><b>Reading as empty is a design decision, not a fallback.</b>
/// The alternative — refusing to start because a cache will not decrypt —
/// would take a member's whole app away over messages the server can send
/// again. Every path here therefore has to end in "no messages" rather
/// than in an exception, and the ones that matter are unreachable by hand:
/// nobody truncates their own history file to find out.</para>
/// </summary>
public sealed class HistoryRecoveryTests : IDisposable
{
	private readonly string _directory;
	private readonly string _path;
	private readonly byte[] _key = RandomNumberGenerator.GetBytes(32);

	public HistoryRecoveryTests()
	{
		_directory = Path.Combine(Path.GetTempPath(), "link-tests-" + Guid.NewGuid().ToString("N"));
		_path = Path.Combine(_directory, "messages.bin");
	}

	public void Dispose()
	{
		if (Directory.Exists(_directory))
		{
			Directory.Delete(_directory, recursive: true);
		}
	}

	[Fact]
	public async Task AFileTooShortToBeAnEnvelopeReadsAsEmpty()
	{
		// 12 bytes of nonce plus 16 of tag is the floor. A file at or under
		// it cannot hold ciphertext, and slicing it would throw rather than
		// return — which on the message list means a crash instead of a
		// blank screen.
		Directory.CreateDirectory(_directory);
		await File.WriteAllBytesAsync(_path, new byte[20]);

		Assert.Empty(await New().AllAsync());
	}

	[Fact]
	public async Task AFileEncryptedWithAnotherKeyReadsAsEmpty()
	{
		// The real case: SecureStorage lost the key and a new one was
		// generated, so the existing file is unreadable bytes. That is a
		// lost cache, and the next sync refills it.
		await new JsonMessageHistory(_path, RandomNumberGenerator.GetBytes(32))
			.SaveAsync([Message(1, "Sealed to a key that is gone")]);

		Assert.Empty(await New().AllAsync());
	}

	[Fact]
	public async Task AFileOfRubbishReadsAsEmpty()
	{
		Directory.CreateDirectory(_directory);
		await File.WriteAllBytesAsync(_path, RandomNumberGenerator.GetBytes(256));

		Assert.Empty(await New().AllAsync());
	}

	[Fact]
	public async Task AHistoryThatWasNeverWrittenReadsAsEmpty()
	{
		// First launch. No file, no directory.
		Assert.Empty(await New().AllAsync());
		Assert.Equal(0, await New().PollFromAsync());
	}

	[Fact]
	public async Task ClearingAHistoryThatIsNotThereIsNotAFailure()
	{
		// The member asked for it to be gone, and from where they are
		// standing it is.
		await New().ClearAsync();

		Assert.Empty(await New().AllAsync());
	}

	[Fact]
	public async Task MarkingAMessageReadThatIsNotHeldChangesNothing()
	{
		var history = New();
		await history.SaveAsync([Message(1, "Held")]);

		await history.MarkReadAsync(999);

		var all = await history.AllAsync();
		Assert.Single(all);
		Assert.False(all[0].IsRead);
	}

	[Fact]
	public async Task MarkingAnAlreadyReadMessageDoesNotMoveItsTimestamp()
	{
		// Re-marking happens whenever a message is opened twice. Rewriting
		// the timestamp would be a pointless disk write on the common path
		// and would make "when did I read this" wrong.
		var history = New();
		await history.SaveAsync([Message(1, "Held")]);

		await history.MarkReadAsync(1);
		var first = (await history.AllAsync())[0].ReadAt;

		await history.MarkReadAsync(1);
		var second = (await history.AllAsync())[0].ReadAt;

		Assert.NotNull(first);
		Assert.Equal(first, second);
	}

	[Fact]
	public async Task ClearingLeavesNoMessageOnDiskToRecover()
	{
		// This used to assert that the file was deleted, and clearing now
		// rewrites it instead — it has to leave behind how far it got, or
		// the next poll fetches everything straight back. What the test
		// was protecting is unchanged and is what it now checks: somebody
		// holding the key, which is the strongest position anyone can be
		// in, still recovers nothing. The message is long, so that any of it
		// left behind would show in the size.
		var history = New();
		await history.SaveAsync([Message(1, new string('x', 1000))]);

		Assert.True(File.Exists(_path));

		await history.ClearAsync();

		using var withTheKey = New();

		Assert.Empty(await withTheKey.AllAsync());

		var raw = await File.ReadAllBytesAsync(_path);

		Assert.True(raw.Length < 150, $"A cleared file should hold numbers and nothing else; it is {raw.Length} bytes.");
	}

	[Fact]
	public async Task SigningOutRemovesTheFileAltogether()
	{
		var history = New();
		await history.SaveAsync([Message(1, "Held")]);

		await history.ResetAsync();

		Assert.False(File.Exists(_path));
	}

	[Fact]
	public async Task SenderNamesAreKeptAcrossALaunch()
	{
		using (var history = New())
		{
			await history.RememberSenderNamesAsync(new Dictionary<long, string> { [8] = "Sue M" }, 1788000000);
		}

		using var reopened = New();
		var names = await reopened.SenderNamesAsync();

		Assert.Equal("Sue M", names.Names[8]);
		Assert.Equal(1788000000, names.FetchedAt);
	}

	[Fact]
	public async Task ABrandNewHistoryKnowsNoNames()
	{
		using var history = New();
		var names = await history.SenderNamesAsync();

		Assert.Empty(names.Names);
		Assert.Equal(0, names.FetchedAt);
	}

	[Fact]
	public async Task ClearingMessagesKeepsTheNamesBecauseTheyAreTheDirectorysNotTheConversations()
	{
		using var history = New();
		await history.AdoptAsync(7);
		await history.SaveAsync([Message(1, "Held")]);
		await history.RememberSenderNamesAsync(new Dictionary<long, string> { [8] = "Sue M" }, 1788000000);

		await history.ClearAsync();

		Assert.Empty(await history.AllAsync());
		Assert.Equal("Sue M", (await history.SenderNamesAsync()).Names[8]);
	}

	[Fact]
	public async Task SomeoneElseSigningInDoesNotInheritTheNames()
	{
		using var history = New();
		await history.AdoptAsync(7);
		await history.RememberSenderNamesAsync(new Dictionary<long, string> { [8] = "Sue M" }, 1788000000);

		await history.AdoptAsync(9);

		Assert.Empty((await history.SenderNamesAsync()).Names);
	}

	[Fact]
	public async Task TheSameMemberSigningBackInKeepsTheNames()
	{
		using var history = New();
		await history.AdoptAsync(7);
		await history.RememberSenderNamesAsync(new Dictionary<long, string> { [8] = "Sue M" }, 1788000000);

		await history.AdoptAsync(7);

		Assert.Equal("Sue M", (await history.SenderNamesAsync()).Names[8]);
	}

	[Fact]
	public async Task NamesAreEncryptedWithTheRest()
	{
		using var history = New();
		await history.RememberSenderNamesAsync(new Dictionary<long, string> { [8] = "Sue M" }, 1788000000);

		var raw = await File.ReadAllBytesAsync(_path);

		Assert.DoesNotContain("Sue M", System.Text.Encoding.UTF8.GetString(raw), StringComparison.Ordinal);
	}

	private JsonMessageHistory New() => new(_path, _key);

	private static LinkMessage Message(long id, string subject) => new()
	{
		Id = id,
		Subject = subject,
		Body = "Body of " + subject,
		Sender = "Dave B",
		CreatedAt = 1788000000,
	};
}
