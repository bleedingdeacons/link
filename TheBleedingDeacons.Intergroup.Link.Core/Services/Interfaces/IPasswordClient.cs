namespace TheBleedingDeacons.Intergroup.Link.Services.Interfaces;

/// <summary>
/// Asking for a link to set a password, and setting it. Both happen before anybody is signed in.
/// </summary>
public interface IPasswordClient
{
	/// <summary>
	/// Ask for a link to set or reset a password.
	///
	/// <para>Answers true for any address the server accepted the request
	/// for, which is every syntactically valid one. It deliberately does
	/// not say whether a link was actually sent — that would reveal which
	/// addresses belong to members, which is the thing the endpoint is
	/// careful about. The app must not try to be more helpful than the
	/// server is being.</para>
	/// </summary>
	Task<bool> RequestPasswordLinkAsync(string email, CancellationToken cancellationToken = default);

	/// <summary>
	/// Set a password, using the code from that email.
	/// </summary>
	Task<PasswordSetResult> SetPasswordAsync(string code, string password, CancellationToken cancellationToken = default);
}

/// <summary>What setting a password answered.</summary>
public sealed record PasswordSetResult
{
	public bool Succeeded { get; init; }

	/// <summary>
	/// Why not, in words a member can act on.
	///
	/// <para>The server distinguishes a spent or expired code from a
	/// password its policy refuses, and says so — "that link has
	/// expired" and "please use at least 14 characters" call for
	/// completely different responses from whoever is reading them.</para>
	/// </summary>
	public string Error { get; init; } = string.Empty;

	public static PasswordSetResult Ok() => new() { Succeeded = true };

	public static PasswordSetResult Failed(string error) => new() { Error = error };
}
