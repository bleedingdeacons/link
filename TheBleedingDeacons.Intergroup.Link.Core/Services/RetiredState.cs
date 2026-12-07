using Serilog;

namespace TheBleedingDeacons.Intergroup.Link.Services;

/// <summary>
/// Removes what Link kept before it moved to post-quantum keys: the session, the RSA
/// keypair and the messages.
///
/// <para>Everything Link keeps now has a different name, so none of it can be read by
/// mistake, and a phone that still holds it is simply not signed in. Found by what is
/// there rather than by what is missing: secure storage can read as empty on a phone
/// that hasn't been unlocked since it started.</para>
/// </summary>
public sealed class RetiredState
{
	/// <summary>What the member is told.</summary>
	public const string Reason =
		"Link has been updated, so this phone needs signing in again. "
		+ "Messages from before the update have been removed.";

	private const string SessionName = "link_device_session";
	private const string HistoryFileName = "messages.bin";

	private static readonly string[] SecretNames = [SessionName, "link_device_private_key", "link_device_public_key"];

	private readonly string _directory;
	private readonly Func<string, Task<string?>> _read;
	private readonly Action<string> _remove;

	/// <param name="directory">Where the app keeps its files.</param>
	/// <param name="read">Reads a name from secure storage.</param>
	/// <param name="remove">Removes a name from secure storage.</param>
	public RetiredState(string directory, Func<string, Task<string?>> read, Action<string> remove)
	{
		_directory = directory ?? throw new ArgumentNullException(nameof(directory));
		_read = read ?? throw new ArgumentNullException(nameof(read));
		_remove = remove ?? throw new ArgumentNullException(nameof(remove));
	}

	/// <summary>Whether this launch signed the phone out, so the sign-in screen can say why.</summary>
	public bool SignedOut { get; private set; }

	/// <summary>Remove it. Never throws: whatever is left is tried again at the next launch.</summary>
	public async Task RemoveAsync()
	{
		try
		{
			SignedOut = !string.IsNullOrEmpty(await _read(SessionName).ConfigureAwait(false));

			foreach (var name in SecretNames)
			{
				_remove(name);
			}

			File.Delete(Path.Combine(_directory, HistoryFileName));
		}
#pragma warning disable CA1031 // Deliberately broad: nothing reads any of it, so it must not stop a launch.
		catch (Exception e)
#pragma warning restore CA1031
		{
			Log.Warning(e, "What Link kept before its update could not all be removed");
		}

		if (SignedOut)
		{
			Log.Information("Removed a session from before Link's update; this phone needs signing in again");
		}
	}
}
