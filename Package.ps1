param([string]$OutputDirectory = (Join-Path $PSScriptRoot 'dist'))

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem

$names = @('ClaudeProfileLauncher.exe', 'claude-profile-launcher.exe', 'desktop-profiles.exe', 'ClaudeProfileLauncher-Setup.exe', 'README.md')
if ([IO.File]::Exists((Join-Path $PSScriptRoot 'LICENSE'))) { $names += 'LICENSE' }
$paths = foreach ($name in $names) {
    $path = Join-Path $PSScriptRoot $name
    if (-not [IO.File]::Exists($path)) { throw "Missing package input: $name. Run Build.ps1 first." }
    $path
}

$dir = [IO.Directory]::CreateDirectory($OutputDirectory).FullName
$zip = Join-Path $dir 'ClaudeProfileLauncher-Windows.zip'
$staged = Join-Path $dir ('.package-' + [guid]::NewGuid().ToString('N') + '.zip')
$setupName = 'ClaudeProfileLauncher-Setup.exe'
$stagedSetup = Join-Path $dir ('.setup-' + [guid]::NewGuid().ToString('N') + '.tmp')
try {
    $writer = [IO.Compression.ZipFile]::Open($staged, [IO.Compression.ZipArchiveMode]::Create)
    try {
        foreach ($path in $paths) {
            $null = [IO.Compression.ZipFileExtensions]::CreateEntryFromFile(
                $writer, $path, [IO.Path]::GetFileName($path), [IO.Compression.CompressionLevel]::Optimal)
        }
    } finally { $writer.Dispose() }
    $archive = [IO.Compression.ZipFile]::OpenRead($staged)
    try {
        if ($archive.Entries.Count -ne $names.Count) { throw 'The ZIP contains an unexpected number of files.' }
        foreach ($path in $paths) {
            $name = [IO.Path]::GetFileName($path)
            $entry = $archive.GetEntry($name)
            if ($null -eq $entry) { throw "Missing ZIP entry: $name." }
            $stream = $entry.Open()
            try { $storedHash = (Get-FileHash -InputStream $stream -Algorithm SHA256).Hash }
            finally { $stream.Dispose() }
            if ($storedHash -ne (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash) {
                throw "ZIP content does not match the input file: $name."
            }
        }
    } finally { $archive.Dispose() }

    if ([IO.File]::Exists($zip)) {
        [IO.File]::Replace($staged, $zip, [System.Management.Automation.Language.NullString]::Value)
    } else {
        [IO.File]::Move($staged, $zip)
    }
    $setup = Join-Path $dir $setupName
    [IO.File]::Copy((Join-Path $PSScriptRoot $setupName), $stagedSetup)
    if ([IO.File]::Exists($setup)) {
        [IO.File]::Replace($stagedSetup, $setup, [System.Management.Automation.Language.NullString]::Value)
    } else {
        [IO.File]::Move($stagedSetup, $setup)
    }
    Write-Host "Portable ZIP: $zip"
    Write-Host "Standalone installer: $setup"
} finally {
    if ([IO.File]::Exists($staged)) { [IO.File]::Delete($staged) }
    if ([IO.File]::Exists($stagedSetup)) { [IO.File]::Delete($stagedSetup) }
}
