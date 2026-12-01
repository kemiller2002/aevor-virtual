namespace Aevor.Server

open System.Threading.Tasks
open Microsoft.AspNetCore.Builder
open Microsoft.AspNetCore.Http

/// The participant-facing statement of what this host saves for gameplay,
/// who can see it, how long it is kept and how deletion works (AV-064). It
/// describes this build's behaviour; each claim is backed by a test
/// (PrivacyStatementTests) or by the decision it names. The client renders
/// it from GET /api/privacy, before joining and from the table.
/// docs/privacy/participant-statement.md mirrors it word for word.
module Privacy =
    type Section =
        { Id: string
          Title: string
          Points: string list }

    type Statement =
        { Version: int
          Title: string
          Sections: Section list }

    let statement: Statement =
        { Version = 1
          Title = "What this table keeps, and who sees it"
          Sections =
            [ { Id = "saved"
                Title = "What is saved for play"
                Points =
                  [ "The room's name, its rules package, and each seat's display name and role."
                    "Everything that happens at the table, in order: rolls, draws and played cards, reactions, rulings, scene changes, handout reveals, characters, resources and conditions, notes and reminders."
                    "Corrections are added beside what they correct; nothing is rewritten."
                    "Your seat's credential is stored only as a one-way hash, never as the credential itself."
                    "A practice room is held in the host's memory only and is never written to the database." ] }
              { Id = "who-sees"
                Title = "Who can see it"
                Points =
                  [ "Everyone seated at the table, observers included, sees what happens openly at the table."
                    "Your hand is seen by you and, when the rules package says so, by the game masters. The starter package shows hands to game masters."
                    "A roll made for game masters only is seen only by them. The order of the decks is seen by nobody, not even the game masters."
                    "Your private notes and reminders are seen only by you, until you share a note."
                    "A confusion or friction flag and a debrief are seen by you and the game masters."
                    "The host's operational counters and logs record kinds of events, codes and error types, never what was said or played." ] }
              { Id = "retention"
                Title = "How long it is kept"
                Points =
                  [ "A room is kept until a game master of the room deletes it. Ending a session archives the room; it can be reopened, unchanged."
                    "There is no automatic expiry of rooms yet."
                    "Database backups are kept for the retention period the operator of this deployment sets, and then expire."
                    "Your device keeps your seat credential, the room's name, your preferences and the table you last saw, so you can resume. Clearing this site's data in your browser removes them." ] }
              { Id = "deletion"
                Title = "How deletion works"
                Points =
                  [ "A game master of the room can delete the whole room. The game master is first shown exactly what will be removed, and the deletion goes ahead only if that is still true."
                    "Deletion removes the room's events, seats, credentials, invites, recovery codes and saved checkpoints together. A short record that the room was deleted, by which seat, when and how much was removed, is kept; it holds no gameplay content."
                    "A room another room was copied from (a fork) can be deleted only after its copies."
                    "Deletion does not reach backups already taken; they expire on the deployment's schedule."
                    "A player cannot remove their own part of a room separately. Ask the game master to remove your seat (your seat stops receiving the table) or to delete the room." ] }
              { Id = "research"
                Title = "Research is optional"
                Points =
                  [ "Playing never requires flagging confusion, writing a debrief or anything else for research."
                    "No research dataset is collected or exported from this host yet. Consent will be asked, with its scope, before any optional research data is collected." ] } ] }

    let read (_: SessionHost) (ctx: HttpContext) : Task = Http.respond ctx 200 statement

    let map (host: SessionHost) (app: WebApplication) =
        app.MapMethods("/api/privacy", [ "GET" ], RequestDelegate(read host)) |> ignore
