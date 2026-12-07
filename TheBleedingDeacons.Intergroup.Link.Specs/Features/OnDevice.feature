@manual @ignore
Feature: What only a phone can answer
  On-device acceptance criteria, verified on a handset or an emulator.
  Every one of these is either a platform API, a Firebase delivery, or a
  signing arrangement, and none of them is reachable from a test host.

  They are written down here rather than left in a README because
  several are the sharpest hazards this app has — one of them destroys
  messages permanently and is reached by a perfectly ordinary gesture.

  Rule: Nothing readable crosses Google

    The tray shows the sender's name and "New message". That is all it
    ever shows, because that is all the app puts there.

    Scenario: The notification names the sender and nothing else
      Given a message with a subject and a body
      When it arrives by push with Link closed
      Then the tray shows the sender's name and "New message"
      And neither the subject nor the body appears anywhere on the lock screen

    Scenario: The payload on the wire is ciphertext
      When Fellowship pushes a message
      Then the FCM data carries only the k and p fields
      And neither names the member, the subject or the body

  Rule: A push wakes a closed app, and a poll covers what it does not

    Scenario: A closed app is woken by a push
      Given Link is not running
      When a message is sent to this member
      Then the phone shows a notification
      And opening it shows the message already decrypted

    Scenario: A build with no Firebase configuration still gets everything
      Given an Android build made without google-services.json
      When a message is sent to this member
      Then nothing appears until the app is opened
      And every message is there when it is
      # The same documented state as a phone in a tunnel, and as the
      # iOS head today. Late, not lost.

    Scenario: The token is re-registered at every launch
      Given a handset that enrolled before Firebase had issued a token
      When the app is started
      Then the current token is sent to Fellowship regardless
      # OnNewToken fires on rotation. A handset whose token simply was
      # not ready at enrolment never heard from it, and stayed poll-only
      # permanently while looking healthy from both ends.

  Rule: No server holds the private half, and the retention window is what that costs

    Fellowship holds only the public half of this handset's keypair — but
    it holds the message bodies in plain text and seals them per fetch, so
    losing the key costs nothing the server still has. What the key
    protects is the wire and the notification tray.

    So the thing that actually loses a member's correspondence is not the
    key at all: it is the retention window, and it is the only bound on
    what a fresh install can recover.

    Scenario: Uninstalling loses whatever the intergroup has already swept
      Given a handset holding messages older than the retention window
      When the app is uninstalled and installed again
      Then it enrols as a new device
      And only the messages the intergroup still holds come back
      And the older ones are gone for good
      # This is what `adb uninstall` does, and what deleting and
      # reinstalling a sideloaded iOS build does. Re-signing in place
      # keeps the local history; removing the app does not.

    Scenario: A changed screen lock can invalidate the keystore entry
      Given a handset holding messages
      When the screen lock is changed and the keystore entry is invalidated
      Then the message list shows a key-fault banner
      And Settings offers a new keypair
      And the device row survives, so nobody re-enrols

    Scenario: Signing out clears the history as well as the token
      Given a handset holding messages
      When the member signs out
      Then no message is left on the phone
      And the next member to sign in fetches their own history from the beginning
      # Handing a phone on has to mean the messages are gone from it.
      # History.feature settles what reset does; this is the criterion
      # that sign-out is what calls it.

  Rule: Conversations look like the message they open onto

    Conversations.feature settles which messages sit together and in
    what order. What only a screen can show is that the list is one list,
    and that opening a conversation reads the way opening a message
    always has.

    Scenario: There is one list, not two
      When the message list is shown
      Then there is no Inbox and Sent switch
      And what was received and what was sent are in the same list

    Scenario: A row stands for the whole conversation
      Given a conversation of a sent message and two answers to it
      When the message list is shown
      Then its row carries the first message's subject
      And its second line reads "To Jo B · 2 replies"
      And its time is the newest answer's
      And the ticks are drawn only when the newest message is one this member sent
      And the strip down its side is blue while any message in it is unread

    Scenario: Opening a conversation shows every message in the message view's style
      Given a conversation of three messages
      When its row is tapped
      Then each message is shown in full, oldest first, as the message view shows one
      And each has its own sender or "To …" line, time, and — if sent — ticks
      And the unread ones are marked read

    Scenario: Every message in a conversation can be answered or passed on
      When a conversation is opened
      Then each message carries Reply and Forward
      And Reply opens Compose answering that message
      And Forward opens Compose with nobody chosen and the original quoted

    Scenario: A message that has been answered says so
      Given a message this member has answered from this phone
      When it is opened
      Then under its time it reads "You replied" and when

  Rule: Notifications are the platform's to refuse

    Scenario: A first run asks for what it needs
      Given the app is opened for the first time on Android 13 or later
      When it needs to post notifications
      Then it asks for POST_NOTIFICATIONS
      And a member who says no still has a working app

    Scenario: A phone whose notifications were switched off says so on Settings
      Given notifications are turned off for Link in the phone's own settings
      When Settings is opened
      Then push reads as turned off, in red
      And the words name the phone's own settings as the place to fix it

    Scenario: The arrival sound can be turned off
      Given a member who takes this phone into meetings
      When they turn the arrival sound off
      Then a message landing with the app open makes no noise
      And it still arrives
      # An app that cannot be quietened is an app that gets uninstalled.

  Rule: iOS is designed for and not delivered to

    Scenario: An iOS build collects its messages by polling
      Given an iOS build signed by a free personal team
      When a message is sent to this member
      Then no push arrives
      And the message is there on the next sync
      # aps-environment is grantable only to a paid Developer Program
      # team, so the entitlement is compiled out and Apple gives this
      # build no push token. Firebase still starts, so signing in works.

    Scenario: Sign in with Apple is hidden rather than offered and broken
      Given an iOS build signed by a free personal team
      When the sign-in screen is shown
      Then there is no Continue with Apple button
      And there is no Continue with Google button either
      And the password route is the way in
      # The entitlement is read from the app's own signature, and a free
      # team cannot grant it. Google is Android's alone (2026-11-26).

    Scenario: Sign in with Apple is offered when the paid team signs the app
      Given an iOS build signed by the paid team, with Sign in with Apple on its App ID
      When the sign-in screen is shown
      Then there is a Continue with Apple button, drawn by iOS itself
      And there is no Continue with Google button
      And signing in with it enrols the handset as Google does on Android

    Scenario: Each phone is offered its own platform's account
      Given an Android phone
      When the sign-in screen is shown
      Then there is a Continue with Google button
      And there is no Continue with Apple button

    Scenario: A sideloaded build stops working after seven days
      Given an .ipa re-signed with a free Apple ID
      When seven days pass
      Then the app refuses to launch until it is re-signed
      And re-signing in place keeps the handset's key and its messages
      # Deleting it to reinstall does not — see the uninstall scenario
      # above. Anything past a demonstration wants the paid account.

  Rule: A phone making its keys says so

    KeyGenerationTests covers when the message is shown. That it is drawn,
    with the spinner still turning, is the phone's to answer.

    Scenario: Signing in shows the keys being made
      Given a phone that is not signed in
      When the member signs in
      Then "Generating Security Key" appears under the spinner
      And it has gone once the sign-in finishes

  Rule: Signing out behind a fingerprint keeps the phone on the list

    Once the first sign-in has enrolled a phone that reads fingerprints,
    the sheet is raised to set fingerprint sign-in up. From then on Sign
    out locks rather than removes: the enrolment, the key and the history
    stay, and the finger is the way back in. FingerprintSignInTests covers
    the rules; these are the sheet and the screens.

    Scenario: The first sign-in sets the fingerprint up
      Given a phone with a fingerprint set up in its own settings
      When the member signs in for the first time
      Then the fingerprint sheet is raised once the phone is enrolled
      And a matched finger goes on to the message list
      And Settings shows fingerprint sign-in switched on

    Scenario: A phone with no fingerprint is never asked
      Given a phone with no fingerprint set up
      When the member signs in
      Then no fingerprint sheet is raised
      And Settings has no fingerprint switch
      And Sign out removes the phone, as it always did

    Scenario: Signing out needs only the finger to get back in
      Given a member who set up fingerprint sign-in
      When they sign out from Settings
      Then the fingerprint page is shown, and the sheet raised
      And a matched finger shows the message list with every message still there
      And closing and reopening Link while signed out shows the fingerprint page again

    Scenario: Messages keep arriving while signed out behind a fingerprint
      Given a member signed out behind a fingerprint
      When a message is sent to them
      Then the tray shows the sender's name and "New message"
      And the message is in the list once the finger has been given

    Scenario: A finger the phone does not know does not get in
      Given a member signed out behind a fingerprint
      When somebody else's finger is tried until the phone stops asking
      Then the fingerprint page says why and stays where it is

    Scenario: The phone's own code gets in when the finger does not
      Given a member signed out behind a fingerprint
      When they choose the sheet's "Use PIN" (or the phone's passcode on an iPhone)
      And enter the code they unlock the phone with
      Then the message list is shown with every message still there

    Scenario: Deleting every fingerprint still leaves the code
      Given a member signed out behind a fingerprint
      When every fingerprint is deleted in the phone's own settings
      And Link is opened
      Then the sheet asks for the phone's code
      And the code gets them in

    Scenario: Signing in another way removes the phone first
      Given a member signed out behind a fingerprint
      When they choose Sign in another way and confirm
      Then the phone is revoked on the intergroup's Devices screen
      And the sign-in page is shown

    Scenario: Removing the phone is still the whole way out
      Given a member who set up fingerprint sign-in
      When they choose Remove this phone in Settings and confirm
      Then the phone is revoked on the intergroup's Devices screen
      And the messages held on it are deleted
      And the next sign-in offers to set the fingerprint up again

  Rule: A backup goes through the phone's own sheet and picker

    What the file holds and when it restores is in Backup.feature. What is
    left here is the part only a phone can do.

    Scenario: A backup asks for the finger first
      Given a member who set up fingerprint sign-in
      When they tap Back up messages in Settings
      Then the fingerprint sheet is raised before any passphrase is asked for
      And closing the sheet makes no backup and says nothing

    Scenario: With fingerprint sign-in off, a backup goes straight to the passphrase
      Given a member who has not set up fingerprint sign-in
      When they tap Back up messages in Settings
      Then the passphrase is asked for, twice, under the warning about forgetting it

    Scenario: A backup can be saved to Drive and to Files
      Given a member who has made a backup with a passphrase
      When they save it through the share sheet to Drive, and again to Files
      Then each holds a file named link-backup-<date>.linkbackup
      And Settings says when the last backup was made

    Scenario: A backup comes back from Drive and from Files
      Given a backup saved to Drive and to Files
      When the member chooses each with Restore from a backup and types its passphrase
      Then its messages are on this phone, and its style and switches are back

    Scenario: Clearing and then restoring brings nothing back
      Given a member who has made a backup
      When they clear the messages on this phone and restore that backup
      Then the messages stay cleared, and Link says so

    Scenario: A passphrase is gone once the page is
      Given a member who has typed a passphrase and not used it
      When they leave Settings and come back
      Then the passphrase boxes are closed and empty

    Scenario: A restored phone still has to sign in
      Given a phone that has never held this member's sign-in
      When a backup is opened on the sign-in screen
      Then nothing comes back until the member has signed in

    Scenario: A new phone takes the old one's place
      Given two phones, and a backup made on the first
      When the second opens that backup on the sign-in screen and signs in
      Then the sign-in screen said the first phone would be signed out
      And the first phone is signed out at its next sync
      And the second phone has the messages and can open what was sent since the backup
      And the admin Devices screen shows one device, under the second phone's name

    Scenario: A backup from before a key replacement joins as new
      Given a backup made before this phone's key was replaced
      When another phone opens it on the sign-in screen and signs in
      Then the first phone stays signed in
      And the second phone is a new device with the backup's messages, and says so

    Scenario: Restoring in Settings moves nothing
      Given a second phone already signed in, and a backup made on the first
      When the backup is restored from Settings
      Then the second phone has the messages
      And both phones stay signed in, and it says so

    Scenario: Android's own backup stays off
      When the APK's manifest is read
      Then android:allowBackup is false
