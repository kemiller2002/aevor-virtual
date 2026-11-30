namespace Aevor.Engine

open Aegis

module Operational =
    let aegis = Aegis.configure "Aevor" None [ Sinks.standardError ]

    let validateConfiguration () =
        Bootstrap.validate None aegis
