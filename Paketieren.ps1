param([string]$OutputDirectory = (Join-Path $PSScriptRoot 'dist'))

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem

$names = @('DesktopProfiles.exe', 'Installieren.cmd', 'Installieren.ps1', 'README.md')
if ([IO.File]::Exists((Join-Path $PSScriptRoot 'LICENSE'))) { $names += 'LICENSE' }
$paths = foreach ($name in $names) {
    $path = Join-Path $PSScriptRoot $name
    if (-not [IO.File]::Exists($path)) { throw "Paketdatei fehlt: $name. Bitte zuerst Build.ps1 ausführen." }
    $path
}

$dir = [IO.Directory]::CreateDirectory($OutputDirectory).FullName
$zip = Join-Path $dir 'DesktopProfiles-Windows.zip'
$staged = Join-Path $dir ('.package-' + [guid]::NewGuid().ToString('N') + '.zip')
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
        if ($archive.Entries.Count -ne $names.Count) { throw 'Das ZIP enthält eine unerwartete Anzahl von Dateien.' }
        foreach ($path in $paths) {
            $name = [IO.Path]::GetFileName($path)
            $entry = $archive.GetEntry($name)
            if ($null -eq $entry) { throw "Im ZIP fehlt $name." }
            $stream = $entry.Open()
            try { $storedHash = (Get-FileHash -InputStream $stream -Algorithm SHA256).Hash }
            finally { $stream.Dispose() }
            if ($storedHash -ne (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash) {
                throw "Die Datei $name im ZIP stimmt nicht mit der Eingabedatei überein."
            }
        }
    } finally { $archive.Dispose() }

    if ([IO.File]::Exists($zip)) {
        [IO.File]::Replace($staged, $zip, [System.Management.Automation.Language.NullString]::Value)
    } else {
        [IO.File]::Move($staged, $zip)
    }
    Write-Host "Release-Paket: $zip"
} finally {
    if ([IO.File]::Exists($staged)) { [IO.File]::Delete($staged) }
}
