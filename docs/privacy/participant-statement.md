# What this table keeps, and who sees it

Participant-facing statement for AV-064. The host serves the same text as JSON at `GET /api/privacy` (`src/Aevor.Server/Privacy.fs`), and the client renders it. `PrivacyStatementTests` keeps this page word for word in step with the served statement and checks the claims it can check mechanically. Edit both together.

## What is saved for play

- The room's name, its rules package, and each seat's display name and role.
- Everything that happens at the table, in order: rolls, draws and played cards, reactions, rulings, scene changes, handout reveals, characters, resources and conditions, notes and reminders.
- Corrections are added beside what they correct; nothing is rewritten.
- Your seat's credential is stored only as a one-way hash, never as the credential itself.
- A practice room is held in the host's memory only and is never written to the database.

## Who can see it

- Everyone seated at the table, observers included, sees what happens openly at the table.
- Your hand is seen by you and, when the rules package says so, by the game masters. The starter package shows hands to game masters.
- A roll made for game masters only is seen only by them. The order of the decks is seen by nobody, not even the game masters.
- Your private notes and reminders are seen only by you, until you share a note.
- A confusion or friction flag and a debrief are seen by you and the game masters.
- The host's operational counters and logs record kinds of events, codes and error types, never what was said or played.

## How long it is kept

- A room is kept until a game master of the room deletes it. Ending a session archives the room; it can be reopened, unchanged.
- There is no automatic expiry of rooms yet.
- How long database backups are kept, and whether copies are kept anywhere else, is decided by the hosting platform's backup policy for this deployment, not by this application.
- Your device keeps your seat credential, the room's name, your preferences and the table you last saw, so you can resume. Clearing this site's data in your browser removes them.

## How deletion works

- A game master of the room can delete the whole room. The game master is first shown exactly what will be removed, and the deletion goes ahead only if that is still true.
- Deletion removes the room's events, seats, credentials, invites, recovery codes and saved checkpoints together. A short record that the room was deleted, by which seat, when and how much was removed, is kept; it holds no gameplay content.
- A room another room was copied from (a fork) can be deleted only after its copies.
- Deletion does not reach backups already taken; they expire under the hosting platform's backup policy.
- A player cannot remove their own part of a room separately. Ask the game master to remove your seat (your seat stops receiving the table) or to delete the room.

## Research is optional

- Playing never requires flagging confusion, writing a debrief or anything else for research.
- Flags, debriefs and observed timings are recorded only for a seat that has agreed to share them, and only the scopes it agreed to. You can change or withdraw consent at any time; the latest choice counts for every report and export, and it never affects play. Withdrawing hides what you shared from reports and exports; it does not erase it from the table's record, which the game masters of the room can still read there, and only deleting the room removes it. Your choice applies to the room and to every copy (fork) of it, including copies made later: the latest withdrawal in any of them wins everywhere, records that conflict resolve to the more restrictive choice, and agreeing again counts from then on, never for what was recorded while you had withdrawn. A research export is checked against your choice when it is produced, not when it was asked for.
- A game master can export research data of the seats that agreed to share in exports. It uses pseudonymous participant codes, never display names, and includes your own words only if you agreed to share that kind of text. Practice rooms are never counted or exported.
- Your own words (flag explanations, your debrief, the subject of a timing note) are never in an export unless the designated reviewer has read that exact version and approved it. The reviewer reads only words you agreed to share for research, to check that they do not reveal another player's hidden card, a private action or something that identifies a person. If they do, the reviewer leaves the passage out or asks you for a revised version; nothing is changed or blacked out automatically. If you change your words afterwards, the earlier approval no longer applies and the new version is reviewed again. The default export holds structured data only.
- The pilot is for people 18 or older. Nothing asks for or records your age, birth date or an identity document. Agreeing to research is a separate choice from playing, and playing never depends on it.
- A research export says how many people sat at the table and how many contributed. Together these two numbers can reveal that someone declined; the export never says who. Where a measure would need something a person who declined did privately, that observation is left out and reported as missing coverage, never as zero. Rooms that are not copies of one another get unrelated codes: nothing links your sessions.
- Research exports are kept for 90 days at most. Kevin Miller is the initial export custodian, and keeps each export in a designated encrypted, access-controlled location, never in a public or private code repository, an issue or an email. Anyone else who may hold an export is named individually, with their purpose, in this statement before they receive access. If you withdraw, the custodian deletes or regenerates the copies that hold you; backups expire on their own schedule, and a result already shared cannot be recalled.
- Research data from participants is not published to public repositories.

The host adds one line to this section naming the designated reviewer it is configured with.
