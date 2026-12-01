namespace Aevor.Engine

open Aevor.Contracts
open Aevor.Engine.Protocol

/// Sending a command to the table: the real server, or the scripted one at a
/// practice table (AV-138). A shared action that cannot be sent now is
/// declined in the participant's words, never sent (AV-095).
[<RequireQualifiedAccess>]
module Act =
    let send (model: Model) (label: string) (command: RoomCommand) =
        if model.Practice then Play.submit label command model else Remote.send label command model

    let guarded (model: Model) (label: string) (command: RoomCommand) : Model * Request list =
        match Play.blocked model with
        | Some reason -> { model with Standing = Declined reason }, []
        | None -> send model label command, []
