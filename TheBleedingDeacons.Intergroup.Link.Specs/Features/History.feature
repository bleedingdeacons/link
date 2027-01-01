Feature: This phone's own copy of the messages
  As a member
  I want my messages on my phone and nowhere I did not put them
  So that I can read them on a train and delete them when I am done

  Fellowship deletes messages once the retention window passes, and a
  member is entitled to keep their own copy for longer — or to keep
  none. The server holds what it needs for audit; the handset holds what
  its owner wants.

  Background:
    Given this handset is signed in to Fellowship

  Scenario: The newest message is the one at the top
    Given messages 12 and 13 and 14 are waiting on the server
    When the handset syncs
    Then the messages read 14, 13, 12

  Scenario: What is held survives the app being killed
    A duty phone is killed rather than closed — swiped away, or taken
    for memory.

    Given messages 12 and 13 are waiting on the server
    When the handset syncs
    And the app is killed and opened again
    Then 2 messages are held

  Rule: Clearing is honest about what it does

    It deletes this handset's copies. It does not unsend anything, other
    people still have theirs, and the intergroup's own record is
    untouched. The confirmation dialog says so, because "clear history"
    reads to most people as "delete the messages".

    Scenario: Clearing empties the phone
      Given messages 12 and 13 are held
      When the history is cleared
      Then nothing is held

    Scenario: Clearing leaves nothing on disk to recover
      Given messages 12 and 13 are held
      When the history is cleared
      And the app is killed and opened again
      Then nothing is held

  Rule: What was cleared stays cleared

    A poll asks for everything above where the last one got to, so a store that
    merely deleted its file went back to asking from zero and the server
    refilled it within seconds — in front of a member who had just been
    told it was cleared. What stays behind is numbers inside the same
    encrypted envelope: how far it had got, and the ids of the last few
    minutes' messages, which a poll asks for again in case others arrived
    late. No message, no subject, no sender.
    Until Link is uninstalled, which takes those numbers with it: a
    reinstall fetches back everything the intergroup still holds, and
    the confirmation says so.

    Scenario: The next sync does not fetch back what was cleared
      Given messages 12 and 13 are held
      When the history is cleared
      And the handset syncs
      Then the server was asked for everything above 13
      And nothing is held

    Scenario: Looking back for late arrivals does not fetch back what was cleared
      Given a poll looks back for late arrivals
      And messages 12 and 13 are held
      When the history is cleared
      And the handset syncs
      Then nothing is held

    Scenario: A message that arrives late is not mistaken for one that was cleared
      Given a poll looks back for late arrivals
      And messages 12 and 13 are held
      When the history is cleared
      And message 11 is waiting on the server
      And the handset syncs
      Then the messages read 11

    Scenario: A message deleted before a clear stays gone
      Given a poll looks back for late arrivals
      And messages 12 and 13 are held
      When message 13 is deleted
      And the history is cleared
      And the handset syncs
      Then nothing is held

    Scenario: A message pushed after a clear does not move the poll past what it missed
      Given messages 12 and 13 are held
      When the history is cleared
      And message 14 arrives by push
      And the handset syncs
      Then the server was asked for everything above 13
      And the messages read 14

    Scenario: A message polled after a clear moves the mark on
      Given messages 12 and 13 are held
      When the history is cleared
      And message 14 is waiting on the server
      And the handset syncs
      And the handset syncs
      Then the server was asked for everything above 14
      And the messages read 14

    Scenario: Clearing an empty history does not walk the mark backwards
      Given messages 12 and 13 are held
      When the history is cleared
      And the history is cleared
      And the handset syncs
      Then the server was asked for everything above 13

  Rule: Signing out is not clearing, and the difference matters

    The mark belongs to the member who set it. Left in place for whoever
    signs in next, it would hand them an inbox that silently refuses to
    fetch their own history, with nothing on screen to explain why — so
    signing out resets the store instead of clearing it.

    Resetting deletes the messages but keeps the mark, and the ids of
    anything deleted one at a time, against the member who set them.
    Until 2026-10-31 it kept nothing, and a member who cleared, signed
    out and signed back in watched everything they had cleared come
    back. The same member gets back only what they had not cleared;
    anyone else is adopted onto an empty store and starts from zero.

    The steps below say "reset, as signing out resets it" rather than
    "signs out", and the wording is exact rather than coy: sign-out
    itself is DeviceAuthService's, which is MAUI and therefore not
    reachable from here. That it calls this and not the other is an
    on-device criterion — see OnDevice.feature. What is settled here is
    the difference between the two, which is where the bug would be.

    Scenario: The next member starts from the beginning
      Given member 7 is signed in on this phone
      And messages 12 and 13 are held
      When the history is cleared
      And the history is reset, as signing out resets it
      And member 9 signs in on this phone
      And the handset syncs
      Then the server was asked for everything above 0
      And 2 messages are held

    Scenario: The same member signing back in does not get back what they cleared
      Given member 7 is signed in on this phone
      And messages 12 and 13 are held
      When the history is cleared
      And the history is reset, as signing out resets it
      And member 7 signs in on this phone
      And the handset syncs
      Then the server was asked for everything above 13
      And nothing is held

    Scenario: The same member signing back in gets back what they had not cleared
      Given member 7 is signed in on this phone
      And messages 12 and 13 are held
      When the history is cleared
      And message 14 is waiting on the server
      And the handset syncs
      And the history is reset, as signing out resets it
      And member 7 signs in on this phone
      And the handset syncs
      Then the server was asked for everything above 13
      And the messages read 14

    Scenario: A message deleted before signing out stays deleted
      Given member 7 is signed in on this phone
      And messages 12 and 13 are held
      When message 13 is deleted
      And the history is reset, as signing out resets it
      And member 7 signs in on this phone
      And the handset syncs
      Then the messages read 12

    Scenario: Resetting leaves no messages behind
      Given messages 12 and 13 are held
      When the history is reset, as signing out resets it
      Then nothing is held
      # Signing out on a handed-on phone has to mean the messages are
      # gone from it.
