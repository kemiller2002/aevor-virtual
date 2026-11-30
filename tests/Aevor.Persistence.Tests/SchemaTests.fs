module Aevor.Persistence.Tests.SchemaTests

open Xunit
open Aevor.Persistence

[<Fact>]
let ``the adapter names the event log, receipts and checkpoints`` () =
    for table in [ "room"; "room_event"; "command_receipt"; "room_checkpoint" ] do
        Assert.Contains(table, Schema.tables)
