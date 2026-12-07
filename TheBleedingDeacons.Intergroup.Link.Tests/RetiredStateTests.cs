using TheBleedingDeacons.Intergroup.Link.Services;
using Xunit;

namespace TheBleedingDeacons.Intergroup.Link.Tests;

/// <summary>What Link kept before its post-quantum keys, and that it goes.</summary>
public sealed class RetiredStateTests : IDisposable
{
	private readonly string _directory = Path.Combine(Path.GetTempPath(), "link-retired-" + Guid.NewGuid().ToString("N"));
	private readonly Dictionary<string, string> _secrets = new(StringComparer.Ordinal);

	public RetiredStateTests() => Directory.CreateDirectory(_directory);

	public void Dispose() => Directory.Delete(_directory, recursive: true);

	private string OldHistory => Path.Combine(_directory, "messages.bin");

	private string NewHistory => Path.Combine(_directory, "history.bin");

	private RetiredState Subject => new(_directory, name => Task.FromResult(_secrets.GetValueOrDefault(name)), name => _secrets.Remove(name));

	[Fact]
	public async Task APhoneThatWasSignedInIsSignedOutAndHoldsNothingOld()
	{
		_secrets["link_device_session"] = "{}";
		_secrets["link_device_private_key"] = "private";
		_secrets["link_device_public_key"] = "public";
		await File.WriteAllTextAsync(OldHistory, "old");

		var subject = Subject;
		await subject.RemoveAsync();

		Assert.True(subject.SignedOut);
		Assert.Empty(_secrets);
		Assert.False(File.Exists(OldHistory));
	}

	[Fact]
	public async Task WhatLinkKeepsNowIsLeftAlone()
	{
		_secrets["link_session"] = "{}";
		_secrets["link_device_keys"] = "keys";
		await File.WriteAllTextAsync(NewHistory, "new");

		var subject = Subject;
		await subject.RemoveAsync();

		Assert.False(subject.SignedOut);
		Assert.Equal(2, _secrets.Count);
		Assert.True(File.Exists(NewHistory));
	}

	[Fact]
	public async Task APhoneNeverSignedInIsNotToldItHasBeenSignedOut()
	{
		// Signing in used to leave a key behind when it was given up on.
		_secrets["link_device_private_key"] = "private";

		var subject = Subject;
		await subject.RemoveAsync();

		Assert.False(subject.SignedOut);
		Assert.Empty(_secrets);
	}

	[Fact]
	public async Task StorageThatCanNotBeReadDoesNotStopTheLaunch()
	{
		var subject = new RetiredState(_directory, _ => throw new InvalidOperationException("locked"), _ => { });

		await subject.RemoveAsync();

		Assert.False(subject.SignedOut);
	}

	[Fact]
	public async Task AMemberIsToldEvenWhenNotAllOfItCouldBeRemoved()
	{
		_secrets["link_device_session"] = "{}";
		var subject = new RetiredState(_directory, name => Task.FromResult(_secrets.GetValueOrDefault(name)), _ => throw new InvalidOperationException("locked"));

		await subject.RemoveAsync();

		Assert.True(subject.SignedOut);
	}
}
