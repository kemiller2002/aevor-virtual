module App.Engine.Tests.ExperimentTests

// Experiments stage of the interface: theme packs (AV-103), density (AV-104),
// the text-first hand (AV-105) and the printable view (AV-059, AV-106, AV-156),
// from the model and its projection, never the DOM.

open Xunit
open Aevor.Contracts
open Aevor.Engine
open Aevor.Engine.Protocol

let private page = { Origin = "https://example.org"; Path = "/app/"; Query = "?practice"; Hash = "" }

let private start hash =
    fst (Update.step None (Initialize(1, [ "Navigation"; "Storage"; "Clipboard" ], { page with Hash = hash }, None)))

let private send (model: Model) name value = fst (Update.step (Some model) (Event(name, None, Some value, None)))
let private click model name = send model name ""
let private keyed (model: Model) name key = fst (Update.step (Some model) (Event(name, Some key, None, None)))

let private seated () =
    click (send (start "#/join/room-1") "joinName" "Bo") "claimSeat"

let private gm () =
    click (send (send (start "#/create") "sessionName" "Night") "gmName" "Ann") "createRoom"

let private field (view: View.ViewState) name = view |> List.find (fun (k, _) -> k = name) |> snd

let private text view name =
    match field view name with
    | View.Value(View.Text t) -> t
    | _ -> failwith $"{name} is not text"

let private flag view name =
    match field view name with
    | View.Value(View.Flag f) -> f
    | _ -> failwith $"{name} is not a flag"

let private rows view name =
    match field view name with
    | View.Items r -> r
    | _ -> failwith $"{name} is not a list"

let private col (row: (string * View.Scalar) list) name =
    match row |> List.find (fun (k, _) -> k = name) |> snd with
    | View.Text t -> t
    | _ -> failwith $"{name} is not text"

let private allText (view: View.ViewState) =
    view
    |> List.collect (fun (_, v) ->
        match v with
        | View.Value(View.Text t) -> [ t ]
        | View.Items r -> r |> List.collect (List.choose (fun (_, s) -> match s with | View.Text t -> Some t | _ -> None))
        | _ -> [])
    |> String.concat "\n"

// -- Theme packs (AV-103) --------------------------------------------------------

let private manifest (light: (string * string) list) (version: string) (assets: string) =
    let themeJson overrides =
        let tokens =
            Theming.packs.Head.Light
            |> Map.toList
            |> List.map (fun (k, v) -> k, (overrides |> List.tryFind (fun (o, _) -> o = k) |> Option.map snd |> Option.defaultValue v))
            |> List.filter (fun (k, v) -> v <> "")
        let groups = tokens |> List.groupBy (fun (k, _) -> k.Split('.')[0])
        let body =
            groups
            |> List.map (fun (g, items) ->
                let inner = items |> List.map (fun (k, v) -> $"\"{k.Split('.')[1]}\": \"{v}\"") |> String.concat ","
                $"\"{g}\": {{{inner}}}")
            |> String.concat ","
        $"{{\"color\": {{{body}}}}}"
    $"{{\"schemaVersion\":\"1.0\",\"id\":\"trial\",\"identity\":{{\"name\":\"Trial\"}},\"pack\":{{\"version\":\"{version}\"{assets}}},\"themes\":{{\"light\":{themeJson light},\"dark\":{themeJson []}}}}}"

[<Fact>]
let ``the base theme and the shipped packs are installed and valid`` () =
    let ids = Theming.packs |> List.map _.Id |> Set.ofList
    Assert.True(Set.isSubset (set [ "aevor"; "lanternlit"; "slate-hall" ]) ids)
    Assert.Equal(Theming.installed.Length, Theming.packs.Length)

[<Fact>]
let ``a valid pack loads with its version`` () =
    match Theming.load (manifest [] "2.3.4" "") with
    | Ok pack -> Assert.Equal("2.3.4", pack.Version)
    | Error problems -> failwith $"%A{problems}"

[<Fact>]
let ``a pack missing a required token is refused and says which`` () =
    // An empty value is dropped from the manifest, so the token is absent.
    match Theming.load (manifest [ "focus.ring", "" ] "1.0.0" "") with
    | Error problems -> Assert.Contains(MissingToken("light", "focus.ring"), problems)
    | Ok _ -> failwith "a pack without a focus ring was accepted"

[<Fact>]
let ``a pack whose text is too faint is refused with the ratio it reached`` () =
    match Theming.load (manifest [ "text.secondary", "#b0b0b0" ] "1.0.0" "") with
    | Error problems ->
        Assert.True(problems |> List.exists (function | LowContrast("light", pair, ratio, 4.5) -> pair.StartsWith "text.secondary" && ratio < 4.5 | _ -> false))
        Assert.Contains("4.5 to 1", problems |> List.map Theming.describe |> String.concat " ")
    | Ok _ -> failwith "faint text was accepted"

[<Fact>]
let ``a value that is not a colour, or a version that is not semver, is refused`` () =
    match Theming.load (manifest [ "accent.primary", "teal" ] "1.0.0" "") with
    | Error problems -> Assert.Contains(NotAColour("light", "accent.primary", "teal"), problems)
    | Ok _ -> failwith "a colour name was accepted"
    Assert.True(Result.isError (Theming.load (manifest [] "one" "")))
    Assert.True(Result.isError (Theming.load "not json"))

[<Fact>]
let ``contrast agrees with WCAG for known pairs`` () =
    Assert.Equal(21.0, Theming.contrast "#000000" "#ffffff", 2)
    Assert.Equal(1.0, Theming.contrast "#777777" "#777777", 2)

[<Fact>]
let ``an asset outside brand is never loaded and the pack still activates`` () =
    let assets = ",\"assets\":{\"logo\":{\"url\":\"https://example.org/x.svg\"},\"frame\":{\"url\":\"brand/trial/frame.svg\"},\"art\":{\"url\":\"javascript:alert(1)\"}}"
    match Theming.load (manifest [] "1.0.0" assets) with
    | Ok pack ->
        Assert.True(pack.Logo.IsNone)
        Assert.True(pack.Art.IsNone)
        Assert.Equal(Some "brand/trial/frame.svg", pack.Frame |> Option.map _.Url)
    | Error problems -> failwith $"%A{problems}"

[<Fact>]
let ``a pack without assets falls back to the base theme's emblem and rule`` () =
    let m = send (seated ()) "packChoice" "slate-hall@1.0.0"
    let v = Project.view m
    Assert.Equal("slate-hall", text v "brandAttr")
    Assert.False(flag v "hasPackLogo")
    Assert.True(flag v "noPackLogo")
    Assert.True(flag v "noPackFrame")
    Assert.False(flag v "hasPackArt")

[<Fact>]
let ``a pack with assets projects them`` () =
    let v = Project.view (send (seated ()) "packChoice" "lanternlit@1.0.0")
    Assert.Equal("lanternlit", text v "brandAttr")
    Assert.Equal("brand/lanternlit/logo.svg", text v "packLogo")
    Assert.True(flag v "hasPackFrame")
    Assert.True(flag v "hasPackArt")

[<Fact>]
let ``a choice that cannot be honoured returns to the base theme and says why`` () =
    let v = Project.view (send (seated ()) "packChoice" "lanternlit@0.9.0")
    Assert.Equal("aevor", text v "brandAttr")
    Assert.Contains("not installed", text v "packNote")
    let v = Project.view (send (seated ()) "packChoice" "ghost@1.0.0")
    Assert.Equal("aevor", text v "brandAttr")
    Assert.True(flag v "hasPackNote")

[<Fact>]
let ``a pack that failed validation is never activated`` () =
    let problems = [ LowContrast("light", "text.primary on surface.primary", 2.0, 4.5) ]
    let pack, note = Theming.activate Theming.packs [ "faded", problems ] "faded@1.0.0"
    Assert.Equal("aevor", pack.Id)
    Assert.Contains("was not activated", note)
    Assert.Contains("2.00 to 1", note)

[<Fact>]
let ``the pack choices offer the base theme and each valid pack once`` () =
    let rows = rows (Project.view (seated ())) "packChoices"
    Assert.Equal(Theming.packs.Length, rows.Length)
    Assert.Equal("", col rows.Head "key")

// -- Remembered, per participant (AV-103..105) -------------------------------------------

[<Fact>]
let ``pack, density and hand view are remembered and an unreadable value is ignored`` () =
    let prefs = { Model.defaultPrefs with Pack = "lanternlit@1.0.0"; Density = Compact; HandView = TextFirst; Theme = Dark }
    Assert.Equal(prefs, Model.decodePrefs (Model.encodePrefs prefs))
    Assert.Equal(Model.defaultPrefs, Model.decodePrefs "%%%;pack;density=huge;hand=;==")
    // A value stored before these choices existed still reads.
    Assert.Equal({ Model.defaultPrefs with Theme = Light }, Model.decodePrefs "theme=light;motion=0;muted=0")

[<Fact>]
let ``choosing density and hand view persists them and changes only this participant`` () =
    let m = send (send (seated ()) "densityChoice" "compact") "handViewChoice" "text"
    let v = Project.view m
    Assert.Equal("compact", text v "densityAttr")
    Assert.True(flag v "densityCompact")
    Assert.True(flag v "handText")
    Assert.False(flag v "handIllustrated")

// -- The hand in two views (AV-105) ------------------------------------------------------

let private handView prefsChange =
    let m = prefsChange (seated ())
    Project.view m

[<Fact>]
let ``both hand views project one list: same cards, order, timing, costs and eligibility`` () =
    let illustrated = rows (handView id) "hand"
    let text' = rows (handView (fun m -> send m "handViewChoice" "text")) "hand"
    Assert.Equal<(string * View.Scalar) list list>(illustrated, text')
    for r in illustrated do
        for name in [ "name"; "cost"; "timing"; "eligibility"; "effect" ] do
            Assert.False((col r name = ""), name)

[<Fact>]
let ``eligibility says why a card cannot be played now`` () =
    let m = click (click (seated ()) "rehearseHold") "rollDice"
    let r = rows (Project.view m) "hand" |> List.head
    Assert.Equal("Not playable now.", col r "eligibility")
    Assert.Contains("Waiting for the table", text (Project.view m) "blockReason")
    let free = rows (Project.view (seated ())) "hand" |> List.head
    Assert.Equal("Playable now.", col free "eligibility")

[<Fact>]
let ``switching the hand view keeps the selected card and its play controls`` () =
    let m = seated ()
    let key = match (List.head m.Facts.Hand).Id with CardCopyId k -> k
    let m = keyed m "inspectCard" key
    let m = send m "handViewChoice" "text"
    Assert.Equal(Some(CardCopyId key), m.Draft.Inspected)
    let v = Project.view m
    Assert.True(flag v "inspecting")
    Assert.True(flag v "handText")
    Assert.Contains(rows v "hand", fun r -> col r "key" = key && (r |> List.contains ("selected", View.Flag true)))
    let back = send m "handViewChoice" "illustrated"
    Assert.Equal(Some(CardCopyId key), back.Draft.Inspected)
    // Playing from the text view is the same command as from the illustrated one.
    let played = click m "playCard"
    Assert.Contains("Bo played", allText (Project.view played))

// -- The printable view (AV-059, AV-106, AV-156) -----------------------------------------

[<Fact>]
let ``the print route names the table and needs a seat`` () =
    let m = seated ()
    Assert.True(Result.isOk (Routes.format m.Routing (Print(RoomId "room-1"))))
    let lone = start "#/room/room-1/print"
    Assert.True(flag (Project.view lone) "screenJoin")
    Assert.False(flag (Project.view lone) "screenPrint")

[<Fact>]
let ``a seated player reaches the print view with a link back to the table`` () =
    let m = seated ()
    let v = Project.view m
    Assert.Equal("#/room/room-1/print", text v "printLink")
    let printed, _ = Update.step (Some m) (LocationChanged "#/room/room-1/print")
    let v = Project.view printed
    Assert.True(flag v "screenPrint")
    Assert.False(flag v "screenTable")
    Assert.Equal("#/room/room-1", text v "tableLink")

[<Fact>]
let ``a player's printout holds their own cards and the rules reference`` () =
    let m = seated ()
    let v = Project.view m
    let cards = rows v "printCards"
    Assert.Equal(m.Facts.Hand.Length, cards.Length)
    Assert.Equal<string list>(rows v "hand" |> List.map (fun r -> col r "name"), cards |> List.map (fun r -> col r "name"))
    Assert.NotEmpty(rows v "printRules")
    for c in cards do
        // Every card carries its complete effect, and its category by word and by mark.
        Assert.Equal((Catalogue.all |> List.find (fun d -> d.Name = col c "name")).Effect, col c "effect")
        Assert.StartsWith("Category: ", col c "category")
        Assert.False((col c "categoryMark" = ""))

[<Fact>]
let ``what the viewer may not see is not in a player's printout`` () =
    // Ada joins and holds her own hand; the encounter card is not revealed; a handout portion
    // is shown to Bo only for its greeting.
    let m = click (click (seated ()) "rehearseJoin") "rehearseGmRevealsPortion"
    let printed = allText (Project.view m) |> fun t -> t
    let printable = rows (Project.view m) "printCards" |> List.map (fun r -> col r "key") |> String.concat " "
    Assert.DoesNotContain("The Collapsing Gallery", printable)
    let handouts = rows (Project.view m) "printHandouts"
    Assert.Contains(handouts, fun r -> (col r "text").Contains "lamplight")
    Assert.DoesNotContain(handouts, fun r -> (col r "text").Contains "brass key")
    Assert.DoesNotContain("curator", handouts |> List.map (fun r -> col r "text") |> String.concat " ")
    // Another seat's hand cards are not named by key either.
    let own = m.Facts.Hand |> List.map (fun c -> match c.Id with CardCopyId k -> k) |> Set.ofList
    for r in rows (Project.view m) "printCards" do
        let k = col r "key"
        Assert.True(own.Contains(k.Substring(k.IndexOf '/' + 1)))
    ignore printed

[<Fact>]
let ``a game master may print the whole package, a player may not`` () =
    let g = rows (Project.view (gm ())) "printCards" |> List.map (fun r -> col r "name")
    Assert.Contains("The Collapsing Gallery", g)
    Assert.Equal(Catalogue.all.Length, g.Length)
    Assert.Contains("whole card list", text (Project.view (gm ())) "printScope")
    Assert.DoesNotContain("whole card list", text (Project.view (seated ())) "printScope")

[<Fact>]
let ``the three card categories have distinct marks and borders keys`` () =
    let codes = [ "personal"; "encounter"; "universal" ]
    Assert.Equal(3, codes |> List.map Catalogue.categoryMark |> List.distinct |> List.length)
    Assert.Equal("universal", Catalogue.categoryCode "universal")
    Assert.Equal("personal", Catalogue.categoryCode "Personal")
