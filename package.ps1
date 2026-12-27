[CmdletBinding()]
param(
    [string]$OutputDirectory
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$plugin = 'IfYouGazeLongIntoAbyss3'
$consoleRoot = Join-Path $PSScriptRoot 'tauri-console'
$cargoTarget = Join-Path $consoleRoot 'src-tauri\target\package'
$rulesPath = Join-Path $PSScriptRoot 'packaging\default-rules.json'
if (-not $OutputDirectory) { $OutputDirectory = Join-Path $PSScriptRoot 'artifacts' }
$output = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDirectory)
$null = [IO.Directory]::CreateDirectory($output)
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem

# Only finished archives for the current local date participate in numbering.
function Get-NextArchivePath {
    $stamp = [DateTime]::Now.ToString('yy.MMdd', [Globalization.CultureInfo]::InvariantCulture)
    $prefix = "$plugin-v$stamp."
    $pattern = '^' + [regex]::Escape($prefix) + '([0-9]+)\.zip$'
    [long]$highest = 0
    foreach ($file in Get-ChildItem -LiteralPath $output -File -Filter '*.zip') {
        if ($file.Name -match $pattern) {
            $highest = [Math]::Max($highest, [long]$Matches[1])
        }
    }
    return Join-Path $output "$prefix$($highest + 1).zip"
}

$rules = Get-Content -LiteralPath $rulesPath -Raw -Encoding UTF8 | ConvertFrom-Json
if ($rules.abyssSl.schemaVersion -ne 1 -or $rules.codePolicy.schemaVersion -ne 1 -or $rules.generalSl.schemaVersion -ne 2) {
    throw "Unexpected rule schema in $rulesPath"
}

Push-Location -LiteralPath $PSScriptRoot
try {
    # Packaging must not deploy to a running game.
    dotnet build "$plugin.csproj" -c Release -p:SkipDeploy=true
    if ($LASTEXITCODE -ne 0) { throw 'Plugin build failed.' }

    Set-Location -LiteralPath $consoleRoot
    if (-not (Test-Path -LiteralPath 'node_modules\.bin\tauri.cmd')) {
        npm.cmd ci
        if ($LASTEXITCODE -ne 0) { throw 'Console dependency installation failed.' }
    }
    # An open development console may have target\release\iyglia3-console.exe locked.
    $previousTarget = $env:CARGO_TARGET_DIR
    try {
        $env:CARGO_TARGET_DIR = $cargoTarget
        # Tauri's beforeBuildCommand runs the TypeScript check and Vite build.
        npm.cmd run release
        if ($LASTEXITCODE -ne 0) { throw 'Console build failed.' }
    }
    finally {
        $env:CARGO_TARGET_DIR = $previousTarget
    }
}
finally {
    Pop-Location
}

# Do not include any runtime data, port files, debug symbols or game assemblies.
$files = @(
    (Join-Path $PSScriptRoot "bin\Release\net6.0\$plugin.dll")
    (Join-Path $cargoTarget 'release\iyglia3-console.exe')
    $rulesPath
)
$archivePath = Get-NextArchivePath
$tempPath = Join-Path $output ([IO.Path]::GetRandomFileName())
try {
    $zip = [IO.Compression.ZipFile]::Open($tempPath, [IO.Compression.ZipArchiveMode]::Create)
    try {
        foreach ($path in $files) {
            $file = Get-Item -LiteralPath $path
            if ($file.Length -eq 0) { throw "Empty release file: $path" }
            $null = [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, $path, "$plugin/$($file.Name)")
        }
    }
    finally {
        $zip.Dispose()
    }
    # Same-volume rename, without overwriting an archive from a concurrent build.
    [IO.File]::Move($tempPath, $archivePath)
    Write-Host "Created $archivePath"
}
finally {
    if ([IO.File]::Exists($tempPath)) { [IO.File]::Delete($tempPath) }
}
