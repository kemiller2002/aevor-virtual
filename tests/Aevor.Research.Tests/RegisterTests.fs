/// The export register (DF-AEVOR-2026-0019 item 8): custody, the 90-day expiry,
/// derived copies under the original's expiry, and withdrawal.
module Aevor.Research.Tests.RegisterTests

open System
open Xunit
open Aevor.Contracts
open Aevor.Research

let private at = DateTimeOffset(2026, 12, 1, 20, 0, 0, TimeSpan.Zero)
let private all = [ ShareFlags; ShareDebrief; ShareTiming; ShareInExport ]

let private entry id (keys: string list) =
    ExportRegister.create id at "fam-1" (keys |> List.map (fun k -> { Key = k; Scopes = all }))

let private ok = function Ok v -> v | Error why -> failwith why

[<Fact>]
let ``an export is registered with its custodian and an expiry 90 days after creation (item 8)`` () =
    let e = entry "e1" [ "C-a" ]
    Assert.Equal("Kevin Miller", e.Custodian)
    Assert.Equal(at.AddDays 90.0, e.ExpiresAt)
    Assert.Equal(TimeSpan.FromDays 90.0, ExportRegister.retention)
    Assert.Empty e.Holders
    Assert.True e.Location.IsNone
    Assert.False(ExportRegister.overdue (at.AddDays 89.0) e)
    Assert.True(ExportRegister.overdue (at.AddDays 90.0) e)
    let gone = ExportRegister.apply (at.AddDays 80.0) ConfirmDeletion e |> ok
    Assert.False(ExportRegister.overdue (at.AddDays 200.0) gone)

[<Fact>]
let ``an additional holder is named with a purpose, the location is recorded, derived copies keep the original's expiry (item 8)`` () =
    let e = entry "e1" [ "C-a" ]
    Assert.True((ExportRegister.apply at (AddHolder("", "analysis")) e) |> Result.isError)
    Assert.True((ExportRegister.apply at (AddHolder("Someone", " ")) e) |> Result.isError)
    let e = ExportRegister.apply at (AddHolder("Analyst One", "check coding of flags")) e |> ok
    Assert.True((ExportRegister.apply at (AddHolder("Analyst One", "again")) e) |> Result.isError)
    let e = ExportRegister.apply at (SetLocation "synthetic encrypted project store") e |> ok
    Assert.Equal(Some "synthetic encrypted project store", e.Location)
    let e = ExportRegister.apply at (AddDerivedCopy("coded table", "synthetic workspace")) e |> ok
    Assert.Equal(e.ExpiresAt, ExportRegister.derivedExpiry e)
    // The export is not gone while a derived copy remains.
    Assert.True((ExportRegister.apply at ConfirmDeletion e) |> Result.isError)
    let e = ExportRegister.apply at (DeleteDerivedCopy "coded table") e |> ok
    let e = ExportRegister.apply (at.AddDays 30.0) ConfirmDeletion e |> ok
    Assert.Equal(Some(at.AddDays 30.0), e.DeletionConfirmed)

[<Fact>]
let ``a withdrawal marks only the undeleted exports that hold the participant, and the outcome is recorded (item 8)`` () =
    let one = entry "e1" [ "C-a"; "C-b" ]
    let two = entry "e2" [ "C-b" ]
    let three = ExportRegister.apply at ConfirmDeletion (entry "e3" [ "C-a" ]) |> ok
    let entries, changed = ExportRegister.withdraw "C-a" [] (at.AddDays 1.0) [ one; two; three ]
    Assert.Equal<string list>([ "e1" ], changed)
    Assert.Equal(1, (ExportRegister.unresolved entries).Length)
    // Narrowing to scopes the export did not use is not a withdrawal from it.
    let _, none = ExportRegister.withdraw "C-b" all (at.AddDays 1.0) [ one ]
    Assert.Empty none
    // A second withdrawal of the same participant does not duplicate the pending one.
    let again, second = ExportRegister.withdraw "C-a" [] (at.AddDays 2.0) entries
    Assert.Empty second
    Assert.Equal(1, (ExportRegister.unresolved again).Length)
    let resolved = ExportRegister.apply (at.AddDays 3.0) (RecordWithdrawalOutcome("C-a", Regenerated)) (List.head again) |> ok
    Assert.Empty(ExportRegister.unresolved [ resolved ])
    Assert.True((ExportRegister.apply at (RecordWithdrawalOutcome("C-zzz", Deleted)) one) |> Result.isError)

[<Fact>]
let ``the contributor key is not a seat id, a room id or an export code (item 8)`` () =
    let lineage = ExportLineage.standalone (RoomId "room-9")
    let key = ExportRegister.contributorKey "salt-0123456789abcdef" lineage (SeatId "seat-77")
    Assert.StartsWith("C-", key)
    Assert.DoesNotContain("seat-77", key)
    Assert.DoesNotContain("room-9", key)
    Assert.NotEqual<string>(key, ExportRegister.contributorKey "salt-0123456789abcdef" (ExportLineage.standalone (RoomId "room-10")) (SeatId "seat-77"))
    Assert.NotEqual<string>(key, Export.pseudonym "salt-0123456789abcdef" (RoomId "room-9") (SeatId "seat-77"))
