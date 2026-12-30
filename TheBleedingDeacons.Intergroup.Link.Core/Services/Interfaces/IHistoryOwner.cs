namespace TheBleedingDeacons.Intergroup.Link.Services.Interfaces;

/// <summary>Whose messages these are, as members sign in and out of this phone.</summary>
public interface IHistoryOwner
{
	/// <summary>
	/// Say who this store now belongs to, emptying it first if it belonged
	/// to somebody else.
	///
	/// <para><b>Called at enrolment, and it is what makes losing
	/// authorisation safe.</b> A handset that is refused keeps its
	/// messages — see <c>AuthenticationLost</c> — because the usual cause
	/// is an administrator's change rather than a phone in the wrong
	/// hands, and a member should not lose their correspondence over a
	/// corrected email address. That decision is only defensible if the
	/// messages cannot then be read by whoever signs in next, and this is
	/// where that is enforced.</para>
	///
	/// <para>A store with no owner recorded is treated as somebody else's
	/// and emptied. That is every handset upgrading from a build before
	/// this existed, exactly once, and the alternative is a guess about
	/// whose messages they are.</para>
	/// </summary>
	/// <param name="memberId">The Unity member id now signed in.</param>
	Task AdoptAsync(long memberId, CancellationToken cancellationToken = default);

	/// <summary>
	/// Delete every message, received and sent, keeping only the mark left
	/// by <see cref="IMessageRemoval.ClearAsync"/> and the ids left by
	/// <see cref="IMessageRemoval.DeleteAsync"/>, against the member who set them.
	///
	/// <para>For signing out, and for nothing else. The same member
	/// signing back in gets back what they had not cleared, and not what
	/// they had; the next member on this handset is adopted onto an empty
	/// store by <see cref="AdoptAsync"/> and fetches their own history from
	/// zero.</para>
	/// </summary>
	Task ResetAsync(CancellationToken cancellationToken = default);
}
