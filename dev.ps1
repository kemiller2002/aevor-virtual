# Runs ./dev (a bash script) on Windows through Git for Windows' bash or WSL.
# Not tested on Windows by the author: see docs/development/local.md.
$ErrorActionPreference = "Stop"
$script = Join-Path $PSScriptRoot "dev"

$bash = Get-Command bash -ErrorAction SilentlyContinue
if (-not $bash) {
    $gitBash = Join-Path $env:ProgramFiles "Git\bin\bash.exe"
    if (Test-Path $gitBash) { $bash = $gitBash }
}
if (-not $bash) {
    [Console]::Error.WriteLine("dev: bash was not found. Install Git for Windows (https://gitforwindows.org) or WSL, then run .\dev.cmd again.")
    exit 1
}

& $bash $script @args
exit $LASTEXITCODE
