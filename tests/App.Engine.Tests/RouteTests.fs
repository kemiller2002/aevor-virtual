module App.Engine.Tests.RouteTests

open System
open System.IO
open Xunit
open Limen.Routing
open Aevor.Contracts
open Aevor.Engine

// SAF-URL-1..10 through Limen.Routing: the table is valid, every view
// round-trips, history moves are push/replace as specified, sign-in keeps the
// target, Copy link is absolute, and .echelon/routes.json is the table's
// Inventory.render output byte for byte.

let private routing =
    match Routes.define () with
    | Ok value -> value
    | Error errors -> failwith $"the route table is invalid: %A{errors}"

/// Every view the application has. Extend it with View.
let private views = [ Landing; Create; Join(RoomId "table-7", None); Room(RoomId "table-7") ]

let private generatedPaths count =
    let random = Random 20261008
    let alphabet = "abcdefghijklmnopqrstuvwxyz0123456789-"
    let segment () = String(Array.init (random.Next(1, 9)) (fun _ -> alphabet[random.Next alphabet.Length]))
    List.init count (fun _ -> "/" + String.Join("/", Array.init (random.Next(1, 4)) (fun _ -> segment ())))

[<Fact>]
let ``the route table is valid`` () =
    Assert.True(Result.isOk (Routes.define ()))

[<Fact>]
let ``parse (format view) is the view, for every view`` () =
    for view in views do
        match Routes.format routing view with
        | Ok location -> Assert.Equal<Result<Place, RouteError>>(Ok view, Routes.parse routing location)
        | Error problem -> failwith $"{view} has no location: %A{problem}"

[<Fact>]
let ``a join link names the room and nothing else (AV-154)`` () =
    Assert.Equal<Result<string, BuildError>>(Ok "/join/table-7", Routes.format routing (Join(RoomId "table-7", None)))
    Assert.Equal<Result<Place, RouteError>>(Ok(Join(RoomId "table-7", None)), Routes.parse routing "/join/table-7")

[<Fact>]
let ``a join link may carry its invitation, and it round-trips`` () =
    let place = Join(RoomId "table-7", Some "inv-abc")
    Assert.Equal<Result<string, BuildError>>(Ok "/join/table-7?invite=inv-abc", Routes.format routing place)
    Assert.Equal<Result<Place, RouteError>>(Ok place, Routes.parse routing "/join/table-7?invite=inv-abc")

[<Fact>]
let ``format (parse url) is the canonical url, and an unknown url is a typed not-found`` () =
    Assert.Equal<Result<string, BuildError>>(Ok "/", Routes.format routing Landing)

    for path in generatedPaths 500 do
        match Routes.parse routing path with
        | Ok view -> Assert.Equal<Result<string, BuildError>>(Ok path, Routes.format routing view)
        | Error RouteError.NotFound -> ()
        | Error other -> failwith $"{path}: %A{other}"

[<Fact>]
let ``a deep link is adopted without a push and replaced by its canonical form`` () =
    let state, view, effect = Routes.adopt routing Navigation.initial "/"
    Assert.Equal<Result<Place, RouteError>>(Ok Landing, view)
    Assert.Equal(None, effect)
    Assert.Equal(Some "/", state.Current)

    let _, _, corrected = Routes.adopt routing Navigation.initial "/?undeclared=1"
    Assert.Equal(Some(NavigationEffect.Replace "/"), corrected)

[<Fact>]
let ``navigation pushes, refinement replaces, and the current place is no move`` () =
    let elsewhere = { Current = Some "/sign-in" }

    match Routes.navigate routing elsewhere Landing with
    | Ok(_, effect) -> Assert.Equal(Some(NavigationEffect.Push "/"), effect)
    | Error problem -> failwith $"%A{problem}"

    match Routes.refine routing elsewhere Landing with
    | Ok(_, effect) -> Assert.Equal(Some(NavigationEffect.Replace "/"), effect)
    | Error problem -> failwith $"%A{problem}"

    match Routes.navigate routing { Current = Some "/" } Landing with
    | Ok(_, effect) -> Assert.Equal(None, effect)
    | Error problem -> failwith $"%A{problem}"

[<Fact>]
let ``sign-in keeps the target and returns to it, never outside the application`` () =
    match Routes.signInFor routing "/" with
    | Ok location -> Assert.StartsWith("/sign-in?returnTo=", location)
    | Error problem -> failwith $"%A{problem}"

    Assert.Equal("/", Routes.afterSignIn routing (ReturnTo.capture routing.Table "/"))
    Assert.Equal("/", Routes.afterSignIn routing (Some "//evil.example/"))
    Assert.Equal("/", Routes.afterSignIn routing None)

[<Fact>]
let ``copy link is the absolute hash url of the canonical location`` () =
    let page = { Origin = "https://example.org"; Path = "/app/"; Query = ""; Hash = "#/" }
    Assert.Equal("https://example.org/app/#/", Routes.share page "/")

[<Fact>]
let ``the committed route inventory is the table's Inventory.render output, byte for byte`` () =
    let rec find (directory: DirectoryInfo) =
        let candidate = Path.Combine(directory.FullName, ".echelon", "routes.json")

        if File.Exists candidate then candidate
        else
            match directory.Parent with
            | null -> failwith ".echelon/routes.json not found above the test output"
            | parent -> find parent

    let path = find (DirectoryInfo AppContext.BaseDirectory)

    // `AEVOR_WRITE_ROUTES=1 dotnet test` regenerates the inventory in place.
    if Environment.GetEnvironmentVariable "AEVOR_WRITE_ROUTES" = "1" then
        File.WriteAllText(path, Routes.inventory routing)

    let committed = File.ReadAllText path
    Assert.Equal(Routes.inventory routing, committed)
