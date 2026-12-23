namespace TheBleedingDeacons.Intergroup.Link.Services.Interfaces;

/// <summary>
/// The clearable message history this handset keeps.
///
/// <para><b>Why there is one at all.</b> Fellowship deletes messages once
/// the retention window passes, and a member is entitled to keep their
/// own copy for longer — or to keep none. The server holds what it needs
/// for audit; the handset holds what its owner wants to read on a train.
/// </para>
///
/// <para><b>Why it is clearable, and what clearing actually does.</b>
/// <see cref="IMessageRemoval.ClearAsync"/> deletes the local store and remembers how far
/// it had got, so what was cleared stays cleared. It does not tell the
/// server anything and it does not un-send anything: other people still
/// have their copies, and the intergroup's own record is untouched. That
/// is worth saying plainly on the screen that offers it, because "clear
/// history" reads to most people like "delete the messages", and it is
/// only ever this phone's copies.</para>
///
/// <para><b>Why remembering is the whole trick.</b> A poll asks for
/// everything above <see cref="IMessageStore.PollFromAsync"/>, so a store that merely
/// deleted its file went back to asking from zero and the server refilled
/// it within seconds — leaving a button whose entire visible effect was
/// nothing at all. Clearing therefore leaves a mark behind, and the next
/// poll starts no lower than that mark.</para>
///
/// <para><b>Which is exactly why signing out must not use it.</b> The
/// mark belongs to the member who set it. Left in place for whoever signs
/// in next, it would hand them an inbox that silently refuses to fetch
/// their own history, with nothing on screen to explain why — so sign-out
/// calls <see cref="IHistoryOwner.ResetAsync"/> instead, which deletes the messages but
/// keeps the mark against its member. The same member signing back in
/// finds it still there; anyone else is adopted onto an empty store.</para>
/// </summary>
public interface IMessageHistory :
	IMessageStore,
	IMessageRemoval,
	IHistoryOwner,
	ISenderNameStore,
	IHistoryBackup
{
}
