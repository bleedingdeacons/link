Feature: Welcoming members who join Link
  As a member
  I want to see when somebody joins Link
  So that I can welcome them

  Joining is a member's first phone. Firebase records it, and pushes a notice
  to every other member's phones. A push can be lost, so the phone also reads
  the record every time it syncs, and shows a card for each new member it
  hasn't cleared. Tapped twice, a card starts a welcome; swiped either way, it
  goes. These are the rules for which cards the phone shows.

  Every time is on one day, and it is now 18:00 unless a scenario says otherwise.

  Background:
    Given this phone is member 7's device "d_mine"
    And this phone first looked at 09:00
    And the directory lists member 8 as "Sue B" and member 9 as "Tom H"

  Rule: Somebody who joined since this phone first looked is shown until cleared

    Scenario: A new member is shown by name
      Given member 8 joined at 10:00
      When the phone checks who has joined
      Then it shows "Sue B has joined Link."

    Scenario: Two new members are shown newest first
      Given member 8 joined at 10:00
      And member 9 joined at 11:00
      When the phone checks who has joined
      Then it shows cards for "Tom H" and "Sue B"

    Scenario: A cleared card isn't shown again
      Given member 8 joined at 10:00
      And member 9 joined at 11:00
      And the member has cleared the card for member 8
      When the phone checks who has joined
      Then it shows cards for "Tom H"

    Scenario: Clearing on another sign-in on this phone doesn't count
      Given member 8 joined at 10:00
      And the member cleared the card for member 8 while this phone was device "d_old"
      When the phone checks who has joined
      Then it shows cards for "Sue B"

  Rule: Not everybody who joined is shown

    Scenario: The member's own joining isn't shown to them
      Given member 7 joined at 10:00
      When the phone checks who has joined
      Then it shows no cards

    Scenario: Somebody who joined before this phone first looked isn't shown
      Given member 8 joined at 08:00
      When the phone checks who has joined
      Then it shows no cards

    Scenario: A phone looking for the first time is shown the last day's joins
      Given this phone has never looked
      And member 8 joined at 10:00
      When the phone checks who has joined
      Then it shows cards for "Sue B"

    Scenario: Somebody who joined more than thirty days ago isn't shown
      Given this phone first looked 40 days ago
      And member 8 joined 31 days ago
      And member 9 joined 29 days ago
      When the phone checks who has joined
      Then it shows cards for "Tom H"

    Scenario: Somebody the directory doesn't list isn't shown
      Given member 12 joined at 10:00
      When the phone checks who has joined
      Then it shows no cards

  Rule: A record that can't be read changes nothing

    Scenario: The record of joins can't be read
      Given member 8 joined at 10:00
      And the record of joins can't be read
      When the phone checks who has joined
      Then the check couldn't be made

    Scenario: The directory can't be reached to name them
      Given member 8 joined at 10:00
      And the directory can't be reached
      When the phone checks who has joined
      Then the check couldn't be made

    Scenario: A name already learned isn't asked for again
      Given member 8 joined at 10:00
      And the phone has checked who has joined
      When the phone checks who has joined
      Then it shows cards for "Sue B"
      And the directory was asked once

    Scenario: A phone that isn't signed in checks nothing
      Given this phone is not signed in
      When the phone checks who has joined
      Then the check couldn't be made

  Rule: A pushed notice says who joined, and nothing more

    Scenario: A notice is read from its push
      When a push arrives with type "joined" and member "8"
      Then it is a notice that member 8 joined

    Scenario Outline: A push that isn't a join notice is ignored
      When a push arrives with type "<type>" and member "<member>"
      Then it is not a join notice

      Examples:
        | type   | member |
        | device | 8      |
        | joined |        |
        | joined | 0      |
        | joined | -8     |
        | joined | eight  |
