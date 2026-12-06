$ErrorActionPreference = 'Stop'

$framework = if ([Environment]::Is64BitOperatingSystem) { 'Framework64' } else { 'Framework' }
$compiler = Join-Path $env:WINDIR "Microsoft.NET\$framework\v4.0.30319\csc.exe"
if (-not [IO.File]::Exists($compiler)) {
    throw 'Zum Bauen wird der C#-Compiler von .NET Framework 4.x benötigt.'
}

$sources = @(Get-ChildItem -LiteralPath $PSScriptRoot -Filter '*.cs' -File | Sort-Object Name |
    ForEach-Object { $_.FullName })
$output = Join-Path $PSScriptRoot 'DesktopProfiles.exe'
$stagingDir = Join-Path $PSScriptRoot ('.build-' + [guid]::NewGuid().ToString('N'))
$staged = Join-Path $stagingDir 'DesktopProfiles.exe'
$options = @(
    '/nologo', '/target:winexe', '/platform:anycpu', '/langversion:5', '/codepage:65001', '/optimize+',
    '/reference:System.Management.dll', '/reference:System.Drawing.dll', '/reference:System.Windows.Forms.dll',
    '/reference:Microsoft.CSharp.dll',
    "/win32manifest:$(Join-Path $PSScriptRoot 'app.manifest')",
    "/win32icon:$(Join-Path $PSScriptRoot 'DesktopProfiles.ico')",
    "/out:$staged"
)

$null = [IO.Directory]::CreateDirectory($stagingDir)
try {
    & $compiler @options @sources
    if ($LASTEXITCODE -ne 0) { throw "Der Build ist fehlgeschlagen (Compiler-Code $LASTEXITCODE)." }
    if ([IO.File]::Exists($output)) {
        [IO.File]::Replace($staged, $output, [System.Management.Automation.Language.NullString]::Value)
    } else {
        [IO.File]::Move($staged, $output)
    }
    Write-Host "Erstellt: $output"
} finally {
    if ([IO.File]::Exists($staged)) { [IO.File]::Delete($staged) }
    [IO.Directory]::Delete($stagingDir)
}
