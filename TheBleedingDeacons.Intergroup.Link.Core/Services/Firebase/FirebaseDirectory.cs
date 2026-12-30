using TheBleedingDeacons.Intergroup.Link.Models;
using TheBleedingDeacons.Intergroup.Link.Services.Interfaces;

namespace TheBleedingDeacons.Intergroup.Link.Services;

/// <summary>
/// The member list, asked of the site as this phone, and this member's own name out of it.
/// </summary>
internal sealed class FirebaseDirectory(FirebaseRequests requests, ISiteClient site) : IDirectoryClient
{
	private readonly FirebaseIdentity _identity = requests.Identity;
	private readonly ISiteClient _site = site;

	/// <summary>This member's name from the directory, which is the only place it is known.</summary>
	private string? _ownName;

	public async Task<FellowshipDirectory> FetchDirectoryAsync(string token, CancellationToken cancellationToken = default)
	{
		var (user, _) = await _identity.CurrentAsync(token, cancellationToken).ConfigureAwait(false);
		if (user is null)
		{
			return FellowshipDirectory.Empty;
		}

		var directory = await _site.FetchDirectoryAsync(user.IdToken, cancellationToken).ConfigureAwait(false);
		var own = directory.Members.FirstOrDefault(member => member.Id == user.MemberId);

		if (own is not null)
		{
			_ownName = own.Name;
		}

		return directory;
	}

	/// <summary>The name to seal, or null when it can't be found out at all.</summary>
	public async Task<string?> OwnNameAsync(string token, CancellationToken cancellationToken)
	{
		if (_ownName is not null)
		{
			return _ownName;
		}

		var directory = await FetchDirectoryAsync(token, cancellationToken).ConfigureAwait(false);

		// A member with no anonymous name isn't listed, and has no name to seal.
		// An empty directory means it couldn't be asked, and sending needs
		// WordPress anyway.
		return directory.Members.Count == 0 ? null : _ownName ?? string.Empty;
	}

	/// <summary>After a sign-in or a sign-out, when the name kept could be somebody else's.</summary>
	public void ForgetOwnName() => _ownName = null;
}
