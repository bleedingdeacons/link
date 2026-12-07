using TheBleedingDeacons.Intergroup.Link.Services;
using TheBleedingDeacons.Principle.Keys;
using Xunit;

namespace TheBleedingDeacons.Intergroup.Link.Tests;

/// <summary>
/// The message under the sign-in screen's spinner while the phone makes its keys.
/// </summary>
public class KeyGenerationTests
{
	private readonly HeldKeyStore _store = new();

	[Fact]
	public void It_says_what_the_phone_is_doing() =>
		Assert.Equal("Generating Security Key", KeyGeneration.Message);

	[Fact]
	public void Nothing_is_shown_before_a_sign_in() =>
		Assert.False(new KeyGeneration(_store).IsShown);

	[Fact]
	public async Task It_is_shown_while_the_keys_are_made_and_hidden_after()
	{
		var subject = new KeyGeneration(_store, TimeSpan.Zero);
		var hidden = Hidden(subject);

		var generating = subject.GenerateAsync(TestContext.Current.CancellationToken);

		Assert.True(subject.IsShown);
		Assert.False(hidden.IsCompleted);

		_store.Finish();

		Assert.Same(_store.Made, await generating);
		await hidden.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
		Assert.False(subject.IsShown);
	}

	[Fact]
	public async Task The_callers_thread_is_left_free_to_draw_it()
	{
		using var gate = new ManualResetEventSlim();
		_store.Finish();
		_store.Blocking = gate;

		// On this thread, this would not come back until the gate opened.
		var generating = new KeyGeneration(_store, TimeSpan.Zero).GenerateAsync(TestContext.Current.CancellationToken);

		Assert.False(generating.IsCompleted);

		gate.Set();
		await generating;
	}

	[Fact]
	public async Task The_sign_in_does_not_wait_for_it_to_be_read()
	{
		_store.Finish();
		var subject = new KeyGeneration(_store, Timeout.InfiniteTimeSpan);

		await subject.GenerateAsync(TestContext.Current.CancellationToken)
			.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

		Assert.True(subject.IsShown);
	}

	[Fact]
	public async Task It_is_hidden_when_the_keys_cannot_be_made()
	{
		var subject = new KeyGeneration(_store, TimeSpan.Zero);
		var hidden = Hidden(subject);

		_store.Fail();

		await Assert.ThrowsAsync<SecretUnavailableException>(() => subject.GenerateAsync(TestContext.Current.CancellationToken));
		await hidden.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
	}

	private static Task Hidden(KeyGeneration subject)
	{
		var hidden = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		subject.Changed += (_, _) =>
		{
			if (!subject.IsShown)
			{
				hidden.TrySetResult();
			}
		};

		return hidden.Task;
	}

	/// <summary>A key store that makes its keys when it's told to.</summary>
	private sealed class HeldKeyStore : IDeviceKeyStore
	{
		private readonly TaskCompletionSource<DeviceKeys> _made = new(TaskCreationOptions.RunContinuationsAsynchronously);

		public DeviceKeys Made { get; } = DeviceKeys.Generate(signing: true);

		/// <summary>Solid work, as making real keys is, until this is set.</summary>
		public ManualResetEventSlim? Blocking { get; set; }

		public void Finish() => _made.SetResult(Made);

		public void Fail() => _made.SetException(new SecretUnavailableException("locked"));

		public Task<DeviceKeys> RegenerateAsync(CancellationToken cancellationToken = default)
		{
			Blocking?.Wait(TimeSpan.FromSeconds(10), CancellationToken.None);

			return _made.Task;
		}

		public Task<DeviceKeys?> LoadAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();

		public Task<DeviceKeys> LoadOrCreateAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();

		public Task ReplaceAsync(DeviceKeys keys, CancellationToken cancellationToken = default) => throw new NotSupportedException();

		public Task ClearAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
	}
}
