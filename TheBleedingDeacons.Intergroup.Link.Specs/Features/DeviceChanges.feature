Feature: Seeing changes to the member's devices
  As a member
  I want to be told when a phone is added to my account
  So that a phone I didn't add can't quietly receive my messages

  The intergroup's site decides who a member is. A site that had been broken
  into could add a phone as any member, or give one of their phones a new key,
  and receive their messages from then on. That can't be prevented from a
  phone, so it is made visible: Firebase records every change, and the member's
  phones read their own member's record.

  A notice is pushed to the member's other phones as well, but a push can be
  lost, so the phone also checks the record every time it syncs. These are the
  rules for what that check shows.

  Background:
    Given this phone is device "d_mine" on the account
    And this phone joined the account at 10:00

  Rule: A change that gives another phone access is shown until the member answers it

    Scenario: A phone added after this one joined is shown
      Given phone "d_other" was added at 11:00
      When the phone checks for changes
      Then it shows "enrol" on "d_other" at 11:00

    Scenario: A new key and a takeover are shown too
      Given phone "d_other" was added at 11:00
      And phone "d_other" was given a new key at 12:00
      When the phone checks for changes
      Then it shows "replaceKey" on "d_other" at 12:00

    Scenario: A takeover is shown
      Given phone "d_other" was taken over at 11:00
      When the phone checks for changes
      Then it shows "takeOver" on "d_other" at 11:00

    Scenario: Once the member says it was them, it isn't shown again
      Given phone "d_other" was added at 11:00
      And the member has said the change at 11:00 was them
      When the phone checks for changes
      Then it shows nothing

    Scenario: A change after the one answered is still shown
      Given phone "d_other" was added at 11:00
      And the member has said the change at 11:00 was them
      And phone "d_third" was added at 12:00
      When the phone checks for changes
      Then it shows "enrol" on "d_third" at 12:00

    Scenario: Answering an older change doesn't move the mark back
      Given phone "d_other" was added at 11:00
      And phone "d_third" was added at 12:00
      And the member has said the change at 12:00 was them
      And the member has said the change at 11:00 was them
      When the phone checks for changes
      Then it shows nothing

  Rule: What isn't news isn't shown

    Scenario: A phone added before this one joined is not shown
      Given phone "d_other" was added at 09:00
      When the phone checks for changes
      Then it shows nothing

    Scenario: A change to this phone itself is not shown
      Given phone "d_mine" was given a new key at 11:00
      When the phone checks for changes
      Then it shows nothing

    Scenario: A change that only takes access away is not shown
      Given phone "d_other" was signed out by the intergroup at 11:00
      When the phone checks for changes
      Then it shows nothing

    Scenario: An answer given on an earlier sign-in on this phone doesn't count
      Given the member said the change at 12:00 was them while this phone was device "d_before"
      And phone "d_other" was added at 11:00
      When the phone checks for changes
      Then it shows "enrol" on "d_other" at 11:00

    Scenario: A phone that joined before the record began sees the newest change once
      Given this phone's joining is not in the record
      And phone "d_other" was added at 09:00
      When the phone checks for changes
      Then it shows "enrol" on "d_other" at 09:00

  Rule: A record that can't be read is not an empty one

    Scenario: Firebase can't be reached
      Given phone "d_other" was added at 11:00
      And the record of changes can't be read
      When the phone checks for changes
      Then it shows nothing
      And the history can't be shown

    Scenario: A phone that isn't signed in has no history
      Given this phone is not signed in
      When the phone checks for changes
      Then it shows nothing
      And the history can't be shown

  Rule: The history lists every change, newest first, and marks this phone

    Scenario: The history marks which change was this phone
      Given phone "d_other" was added at 11:00
      And phone "d_other" was signed out by the intergroup at 12:00
      When the member opens the history
      Then the history lists "adminRevoke" on "d_other", "enrol" on "d_other" and "enrol" on "d_mine"
      And only the change on "d_mine" is marked as this phone
