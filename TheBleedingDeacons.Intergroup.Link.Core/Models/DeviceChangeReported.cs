namespace TheBleedingDeacons.Intergroup.Link.Models;

/// <summary>
/// A notice was pushed that the member's devices changed.
///
/// <para>Sent through <c>WeakReferenceMessenger</c> by the push handlers, as
/// <see cref="MessageReceived"/> is, so a message list that is open checks the
/// record straight away instead of at its next sync.</para>
/// </summary>
public sealed record DeviceChangeReported(DeviceNotice Notice);
