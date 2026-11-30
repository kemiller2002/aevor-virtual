module Aevor.Server.Program

open Microsoft.AspNetCore.Builder

/// Placeholder entry point; EQ-087 composes the session host here.
[<EntryPoint>]
let main args =
    let app = WebApplication.CreateBuilder(args).Build()
    app.MapGet("/health", System.Func<string>(fun () -> "ok")) |> ignore
    app.Run()
    0
