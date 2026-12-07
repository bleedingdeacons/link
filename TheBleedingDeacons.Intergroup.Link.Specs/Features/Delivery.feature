Feature: A message arrives, however it travelled
  As a member of the fellowship
  I want a message to reach me whether or not the push did
  So that "I never got it" is not something the network gets to decide

  Every message is stored by Fellowship before any push is attempted, and
  Link polls as well as listening. A phone in a tunnel catches up when it
  surfaces; a handset whose FCM token silently rotated still gets its
  messages; a build with no google-services.json gets all of them, just
  later.

  Background:
    Given this handset is signed in to Fellowship

  Rule: Push and poll are the same message by different routes

    A pushed envelope and a polled one are the same bytes in the same
    format, so there is one place that opens them and one path into the
    history. A push handler that knew how to decrypt is how the two
    routes drift apart until a message displays differently depending on
    how it arrived.

    Scenario: A pushed message is opened and kept
      When message 12 arrives by push
      Then message 12 is held
      And its subject reads "Intergroup meeting moved"

    Scenario: A polled message is opened and kept
      Given message 12 is waiting on the server
      When the handset syncs
      Then message 12 is held
      And its subject reads "Intergroup meeting moved"

    Scenario: A message that arrived by push is not received twice
      When message 12 arrives by push
      And message 12 is waiting on the server
      And the handset syncs
      Then 0 messages were received
      And 1 message is held

  Rule: The poll asks for what this handset does not have

    Nothing here assumes a push arrived. A sync asks for everything above
    the highest id a poll has collected, and only a poll moves that mark.
    So a message whose push was dropped, delayed by Doze, or sent to a
    token that has moved on is picked up on the next pass regardless,
    even when a later message's push got through first.

    Until 2026-10-03 the poll started from the highest id held, which a
    push raised. Message 9's push dropped, message 10's arrived, and the
    next sync asked for everything above 10: message 9 was never fetched.

    Scenario: A handset with nothing asks from the beginning
      When the handset syncs
      Then the server was asked for everything above 0

    Scenario: A push does not move where the poll starts
      When message 12 arrives by push
      And the handset syncs
      Then the server was asked for everything above 0

    Scenario: A poll moves where the next poll starts
      Given message 12 is waiting on the server
      When the handset syncs
      And the handset syncs
      Then the server was asked for everything above 12

    Scenario: A dropped push is collected by the next sync
      Given messages 12 and 13 are waiting on the server
      When the handset syncs
      Then 2 messages are held

    Scenario: A dropped push is collected even after a later push arrived
      Given messages 9 and 10 are waiting on the server
      When message 10 arrives by push
      And the handset syncs
      Then message 9 is held
      And 2 messages are held
      And 1 message was received

    Scenario: Deleting the message a later push brought does not lose the one before it
      Given messages 9 and 10 are waiting on the server
      When message 10 arrives by push
      And message 10 is deleted
      And the handset syncs
      Then message 9 is held
      And message 10 is not on this phone

  Rule: A handset that has been away catches up on all of it

    Fellowship hands back a page at a time. It used to hand back the
    newest page, newest first, and the handset then asked from the top of
    it, so a handset more than a page behind never fetched anything
    underneath. It now walks forward from the oldest the handset lacks,
    and says whether there is more.

    Scenario: More than a page waiting is collected in one sync
      Given 120 messages are waiting on the server
      When the handset syncs
      Then 120 messages are held
      And 120 messages were received

  Rule: An empty inbox is an answer; an unreachable server is not

    A caller that conflated them would clear its unread badge every time
    the network dropped.

    Scenario: Nothing new is a successful sync
      When the handset syncs
      Then the sync succeeded
      And 0 messages were received

    Scenario: A server that cannot be reached is a failed sync
      Given Fellowship cannot be reached
      When the handset syncs
      Then the sync failed
      And the unread count is not known

    Scenario: A handset that is not signed in does not ask
      Given this handset is not signed in
      When the handset syncs
      Then the sync failed
      And the server was never asked for anything

    Scenario: The unread total comes from the server rather than being counted here
      Given message 12 is waiting on the server
      And the server says 4 are unread
      When the handset syncs
      Then the unread count is 4

  Rule: A message arriving by push redraws whatever is on screen

    Without this the list goes on showing what it loaded when the page
    appeared, which is wrong in exactly the case that matters most — a
    message arriving while somebody is looking at it. That was the
    observed bug: the notification appeared, the message was stored, and
    the list went on saying "No messages yet" until the page was
    navigated away from and back.

    Scenario: A pushed message announces itself
      When message 12 arrives by push
      Then the list was told about message 12

    Scenario: A synced message does not
      Given message 12 is waiting on the server
      When the handset syncs
      Then the list was told about nothing

  Scenario: A push whose label and message disagree is refused
    The server sets the label, and the sender's phone seals the message. A
    sender who could make them differ could pass a message off as another.

    When an envelope labelled 99 carrying message 12 arrives by push
    Then nothing was opened
    And nothing is held

  Rule: A message too big for its push is fetched

    Google carries 4 KB. Anything longer sends a push that only says which message
    it is, and the phone collects it from Firebase.

    Scenario: The message arrives as any other does
      Given message 12 is waiting on the server
      When a push too small to hold message 12 arrives
      Then message 12 is held

    Scenario: A message swept before the phone could collect it
      When a push too small to hold message 12 arrives
      Then message 12 is held
      And its subject reads "Message unavailable"

    Scenario: No connection leaves it for the next sync
      Given message 12 is waiting on the server
      And Fellowship cannot be reached
      When a push too small to hold message 12 arrives
      Then nothing is held
