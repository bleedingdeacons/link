using TheBleedingDeacons.Principle.Keys;

namespace TheBleedingDeacons.Intergroup.Link.Services;

/// <summary>
/// Makes this phone's keys as it signs in, and says while it is doing so.
///
/// <para>In Link.Core rather than on the sign-in screen so that it can be
/// tested: the screen only shows what <see cref="IsShown"/> says.</para>
/// </summary>
public sealed class KeyGeneration
{
	/// <summary>What the sign-in screen says under its spinner meanwhile.</summary>
	public const string Message = "Generating Security Key";

	/// <summary>Long enough to read. A fast phone makes its keys in less.</summary>
	private static readonly TimeSpan LongEnoughToRead = TimeSpan.FromSeconds(1.5);

	private readonly IDeviceKeyStore _keys;
	private readonly TimeSpan _showFor;
	private int _latest;

	/// <param name="keys">Where the keys are kept.</param>
	/// <param name="showFor">The least time to show the message for.</param>
	public KeyGeneration(IDeviceKeyStore keys, TimeSpan? showFor = null)
	{
		_keys = keys;
		_showFor = showFor ?? LongEnoughToRead;
	}

	/// <summary>Raised when <see cref="IsShown"/> changes, on any thread.</summary>
	public event EventHandler? Changed;

	/// <summary>Whether to show <see cref="Message"/>.</summary>
	public bool IsShown { get; private set; }

	/// <summary>
	/// Replace this phone's keys with new ones.
	///
	/// <para>Off the caller's thread, because making them is solid work: on the
	/// main thread it would stop the spinner and the message being drawn. The
	/// sign-in carries on as soon as there are keys, even when the message has
	/// not been up for long enough to read.</para>
	/// </summary>
	public async Task<DeviceKeys> GenerateAsync(CancellationToken cancellationToken = default)
	{
		var turn = Interlocked.Increment(ref _latest);
		var readable = Task.Delay(_showFor, CancellationToken.None);

		Show(true);

		try
		{
			return await Task.Run(() => _keys.RegenerateAsync(cancellationToken), cancellationToken).ConfigureAwait(false);
		}
		finally
		{
			_ = HideOnceReadAsync(turn, readable);
		}
	}

	/// <summary>Unless another sign-in has begun since, which hides it itself.</summary>
	private async Task HideOnceReadAsync(int turn, Task readable)
	{
		await readable.ConfigureAwait(false);

		if (turn == Volatile.Read(ref _latest))
		{
			Show(false);
		}
	}

	private void Show(bool shown)
	{
		IsShown = shown;
		Changed?.Invoke(this, EventArgs.Empty);
	}
}
