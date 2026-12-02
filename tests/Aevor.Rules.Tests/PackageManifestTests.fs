/// Published package revisions are immutable, and the default starter is
/// release configuration (DF-AEVOR-2026-0014, decisions 12 and 14).
module Aevor.Rules.Tests.PackageManifestTests

open System.IO
open System.Security.Cryptography
open System.Text
open Xunit
open Aevor.Contracts
open Aevor.Rules

let private root =
    let rec up (dir: DirectoryInfo) =
        if File.Exists(Path.Combine(dir.FullName, "App.slnx")) then dir.FullName else up dir.Parent

    up (DirectoryInfo(System.AppContext.BaseDirectory))

let private read (path: string) = File.ReadAllText(Path.Combine(root, "packages", path))

let private sha (text: string) = SHA256.HashData(Encoding.UTF8.GetBytes text) |> System.Convert.ToHexString |> fun h -> h.ToLowerInvariant()

let private manifest =
    match PackageManifest.parse (read "manifest.json") with
    | Ok m -> m
    | Error e -> failwith e

let private r1 = Presets.starterRevision
let private r3 = { r1 with Revision = 3 }

[<Fact>]
let ``every shipped package matches the digest the manifest pins, and nothing is unrecorded (decision 12)`` () =
    Assert.Empty(PackageManifest.problems manifest Presets.builtIn)
    Assert.Equal<PackageRevision list>(Presets.builtIn |> List.map _.Revision |> List.sort, manifest.Published |> List.map _.Revision |> List.sort)

[<Fact>]
let ``the manifest's files are the packages byte for byte`` () =
    for p in Presets.builtIn do
        let (PackageId id) = p.Revision.Package
        let file = $"{id}.r{p.Revision.Revision}.json"
        Assert.Equal(PackageJson.write p, read file)
        Assert.Equal((manifest.Published |> List.find (fun e -> e.Revision = p.Revision)).Sha256, sha (read file))


[<Fact>]
let ``revision 1 is as first published and the offer rule lives in revision 3 (decision 12)`` () =
    // Digests recorded from git: commit a24e4e4 (first published) and commit 6efd17e (offer rule added in place).
    Assert.Equal("bb789316bbbaf21d7bede2a52fcfd5b6bcbce649dafe54de6fae5ccf1d870455", PackageManifest.digest Presets.starter)
    Assert.Equal("ea8e1be9a3f8457593a2670b54de0904e3e3b209df3ae71ce7fbf00a971dfe8e", sha (read "history/aevor-starter.r1.with-offer-rule.6efd17e.json"))
    Assert.DoesNotContain(Presets.starter.DrawRules, fun r -> r.Id = "offer")

    // The altered artifact's content is revision 3, apart from its revision and base.
    let altered = (match PackageJson.parse (read "history/aevor-starter.r1.with-offer-rule.6efd17e.json") with Ok p -> p | Error e -> failwith e)
    Assert.Equal(Presets.starterR3, { altered with Revision = r3; BasedOn = Some r1 })

    // Revision 2 keeps the offer rule it was published with, and is unchanged.
    Assert.Contains(Presets.starterR2.DrawRules, fun r -> r.Id = "offer")
    Assert.Equal("a1945473946cd557f8b7f78c1ef298347f63778275a8e4ae6cff88a607cb90c2", PackageManifest.digest Presets.starterR2)

[<Fact>]
let ``different content under an already published revision is rejected (decision 12)`` () =
    let altered = { Presets.starter with DrawRules = Presets.starterR3.DrawRules }
    let problems = PackageManifest.problems manifest [ altered; Presets.starterR2; Presets.starterR3; Presets.starterR4; Presets.starterR5; Presets.advancementDemo ]
    let one = Assert.Single problems
    Assert.Contains("aevor-starter revision 1 changed after it was published", one)

    // A renamed card in a published revision is caught too, and a new revision must be recorded before it ships.
    let renamed = { Presets.starterR2 with Name = "Aevor starter (edited)" }
    Assert.Contains("revision 2 changed", Assert.Single(PackageManifest.problems manifest [ Presets.starter; renamed; Presets.starterR3; Presets.starterR4; Presets.starterR5; Presets.advancementDemo ]))
    let fourth = { Presets.starterR3 with Revision = { r1 with Revision = 7 } }
    Assert.Contains("not in the package manifest", Assert.Single(PackageManifest.problems manifest (Presets.builtIn @ [ fourth ])))

[<Fact>]
let ``a room's events say whether it used the offer rule; where they cannot, it is ambiguous and nothing is rewritten (decision 12)`` () =
    let gm = SeatId "gm"
    let created revision = RoomCreated("Night", revision, gm)
    let offered = OfferMade(OfferId "o1", gm, 1, [ CardCopyId "c1" ], BottomOfSource, PileId "personal")
    Assert.Equal(RoomEvidence.UsedOfferRule, RoomEvidence.classify [ created r1; SessionStarted; offered ])
    Assert.Equal(RoomEvidence.Ambiguous, RoomEvidence.classify [ created r1; SessionStarted ])
    Assert.Equal(RoomEvidence.NotAffected, RoomEvidence.classify [ created Presets.starterR2.Revision; offered ])
    Assert.Equal(RoomEvidence.NotAffected, RoomEvidence.classify [ created r3 ])

[<Fact>]
let ``the default starter is configuration: revision 2, validated against the shipped packages (decision 14)`` () =
    Assert.Equal(Ok Presets.starterR2.Revision, PackageManifest.defaultFrom manifest Presets.builtIn)
    // A default that names a package this build does not ship, or a package that drifted, is refused.
    Assert.True((PackageManifest.defaultFrom manifest [ Presets.starter ]).IsError)
    let drifted = { Presets.starterR2 with Name = "drifted" }
    Assert.True((PackageManifest.defaultFrom manifest [ Presets.starter; drifted; Presets.starterR3; Presets.starterR4; Presets.starterR5 ]).IsError)
    Assert.True((PackageManifest.parse "{}").IsError)
    Assert.True((PackageManifest.parse "not json").IsError)
    // Moving the default is a manifest edit: it names any shipped revision and affects only future rooms.
    Assert.Equal(Ok Presets.starterR3.Revision, PackageManifest.defaultFrom { manifest with Default = Presets.starterR3.Revision } Presets.builtIn)

[<Fact>]
let ``starter revision 5 is revision 4 plus the handoff and group policies, validates, and is not the default (AV-042, decisions 11, 14, 17)`` () =
    let r5 = Presets.starterR5
    Assert.Empty(PackageValidation.validate r5)
    Assert.Equal(Some Presets.starterR4.Revision, r5.BasedOn)
    Assert.Equal(Some { Injuries = Carry; Resources = [ { Resource = "resolve"; Action = Reset } ]; Consequences = Carry }, r5.Handoff)
    Assert.True(r5.Settings.Groups.PlayersMayLeave)
    // Nothing else differs from revision 4.
    let back = { r5 with Revision = Presets.starterR4.Revision; BasedOn = Presets.starterR4.BasedOn; Handoff = None; Settings = Presets.starterR4.Settings }
    Assert.Equal(Presets.starterR4, back)
    // New rooms still get revision 2.
    Assert.Equal(Ok Presets.starterR2.Revision, PackageManifest.defaultFrom manifest Presets.builtIn)

[<Fact>]
let ``the advancement demo is a new package; the default starter and every starter revision are unchanged (decision 16)`` () =
    Assert.Equal(Ok Presets.starterR2.Revision, PackageManifest.defaultFrom manifest Presets.builtIn)
    Assert.Empty(Presets.starter.Advancements)
    Assert.Empty(Presets.starterR2.Advancements)
    Assert.Empty(Presets.starterR3.Advancements)
    let demo = Presets.advancementDemo
    Assert.Equal(Some Presets.starterR2.Revision, demo.BasedOn)
    Assert.Empty(PackageValidation.validate demo)
    Assert.Equal<string list>([ "second-wind" ], demo.Advancements |> List.map _.Id)
    Assert.Equal(GameMasterApproval, demo.Advancements.Head.Approval)
