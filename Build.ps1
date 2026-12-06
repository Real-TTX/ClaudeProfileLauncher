$ErrorActionPreference = 'Stop'
$framework = if ([Environment]::Is64BitOperatingSystem) { 'Framework64' } else { 'Framework' }
$compiler = Join-Path $env:WINDIR "Microsoft.NET\$framework\v4.0.30319\csc.exe"
if (-not [IO.File]::Exists($compiler)) { throw 'The .NET Framework 4.x C# compiler is required.' }

$sources = @(Get-ChildItem -LiteralPath $PSScriptRoot -Filter '*.cs' -File | Sort-Object Name |
    ForEach-Object { $_.FullName })
$stage = Join-Path $PSScriptRoot ('.build-' + [guid]::NewGuid().ToString('N'))
$names = @('DesktopProfiles.exe', 'desktop-profiles.exe', 'ClaudeProfileLauncher.exe',
    'claude-profile-launcher.exe', 'ClaudeProfileLauncher-Setup.exe')
$icon = Join-Path $PSScriptRoot 'DesktopProfiles.ico'
$options = @(
    '/nologo', '/platform:anycpu', '/langversion:5', '/codepage:65001', '/utf8output', '/optimize+',
    '/reference:System.Management.dll', '/reference:System.Drawing.dll', '/reference:System.Windows.Forms.dll',
    '/reference:System.Net.Http.dll', '/reference:System.Runtime.Serialization.dll',
    "/win32manifest:$(Join-Path $PSScriptRoot 'app.manifest')", "/win32icon:$icon"
)
$null = [IO.Directory]::CreateDirectory($stage)
try {
    & $compiler @options /target:winexe "/out:$(Join-Path $stage $names[0])" @sources
    if ($LASTEXITCODE -ne 0) { throw "GUI compilation failed ($LASTEXITCODE)." }
    & $compiler @options /target:exe /main:DesktopProfiles.CliProgram "/out:$(Join-Path $stage $names[1])" @sources (Join-Path $PSScriptRoot 'cli\Program.cs')
    if ($LASTEXITCODE -ne 0) { throw "CLI compilation failed ($LASTEXITCODE)." }
    # Keep the existing executable targets for installed shortcuts, scripts and update handoffs.
    [IO.File]::Copy((Join-Path $stage 'DesktopProfiles.exe'), (Join-Path $stage 'ClaudeProfileLauncher.exe'))
    [IO.File]::Copy((Join-Path $stage 'desktop-profiles.exe'), (Join-Path $stage 'claude-profile-launcher.exe'))
    & (Join-Path $PSScriptRoot 'installer\Build-Setup.ps1') -OutputDirectory $stage

    foreach ($name in $names) {
        $compiled = Join-Path $stage $name
        $target = Join-Path $PSScriptRoot $name
        if ([IO.File]::Exists($target)) {
            [IO.File]::Replace($compiled, $target, [System.Management.Automation.Language.NullString]::Value)
        } else {
            [IO.File]::Move($compiled, $target)
        }
        Write-Host "Built $target"
    }
} finally {
    foreach ($name in $names) { [IO.File]::Delete((Join-Path $stage $name)) }
    [IO.Directory]::Delete($stage)
}
