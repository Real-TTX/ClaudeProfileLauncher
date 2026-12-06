$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$project = Split-Path -Parent $PSScriptRoot
$compiler = @(
    (Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe')
    (Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe')
) | Where-Object { [IO.File]::Exists($_) } | Select-Object -First 1
if (-not $compiler) { throw 'The Windows .NET Framework C# compiler was not found.' }

$tempRoot = [IO.Path]::GetFullPath([IO.Path]::GetTempPath())
$name = 'DesktopProfiles-tests-' + [Guid]::NewGuid().ToString('N')
$scratch = [IO.Path]::GetFullPath((Join-Path $tempRoot $name))
if ([IO.Path]::GetDirectoryName($scratch).TrimEnd('\') -ne $tempRoot.TrimEnd('\') -or
    [IO.Path]::GetFileName($scratch) -ne $name -or [IO.Directory]::Exists($scratch)) {
    throw 'Unable to allocate an isolated test directory.'
}
[void][IO.Directory]::CreateDirectory($scratch)
try {
    $exe = Join-Path $scratch 'StoreTests.exe'
    $storeSources = @((Join-Path $project 'ProfileStore.cs'), (Join-Path $project 'ClaudePairStore.cs'))
    & $compiler /nologo /target:exe /warnaserror+ /utf8output "/out:$exe" @storeSources (Join-Path $PSScriptRoot 'StoreTests.cs')
    if ($LASTEXITCODE -ne 0) { throw "C# compilation failed ($LASTEXITCODE)." }
    & $exe $scratch
    if ($LASTEXITCODE -ne 0) { throw "Profile store tests failed ($LASTEXITCODE)." }

    $bin = Join-Path $scratch 'Mock tools'
    [void][IO.Directory]::CreateDirectory($bin)
    $probe = Join-Path $bin 'claude.exe'
    & $compiler /nologo /target:exe "/out:$probe" (Join-Path $PSScriptRoot 'TerminalProbe.cs')
    if ($LASTEXITCODE -ne 0) { throw 'Terminal probe compilation failed.' }
    # Exercise both native Windows CLIs and an npm-style command shim.
    [IO.File]::WriteAllText((Join-Path $bin 'codex.cmd'), "@echo off`r`n`"%~dp0claude.exe`"`r`n", [Text.Encoding]::ASCII)
    $cliTests = Join-Path $scratch 'CliTests.exe'
    $sources = @(Get-ChildItem -LiteralPath $project -Filter '*.cs' -File | ForEach-Object { $_.FullName })
    $updateReferences = @('/r:System.Net.Http.dll', '/r:System.Runtime.Serialization.dll')
    & $compiler /nologo /codepage:65001 /target:exe /main:DesktopProfiles.CliTests "/out:$cliTests" /r:System.Management.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:Microsoft.CSharp.dll @updateReferences @sources (Join-Path $project 'cli\Program.cs') (Join-Path $PSScriptRoot 'CliTests.cs')
    if ($LASTEXITCODE -ne 0) { throw 'CLI test compilation failed.' }
    & $cliTests $scratch
    if ($LASTEXITCODE -ne 0) { throw "CLI tests failed ($LASTEXITCODE)." }

    $updateTests = Join-Path $scratch 'UpdateTests.exe'
    & $compiler /nologo /codepage:65001 /target:exe /warnaserror+ "/out:$updateTests" @updateReferences (Join-Path $project 'UpdateService.cs') (Join-Path $PSScriptRoot 'UpdateTests.cs')
    if ($LASTEXITCODE -ne 0) { throw 'Updater test compilation failed.' }
    & $updateTests $scratch
    if ($LASTEXITCODE -ne 0) { throw "Updater tests failed ($LASTEXITCODE)." }

    $guiTests = Join-Path $scratch 'GuiTests.exe'
    $guiSources = @('Program.cs', 'AppCatalog.cs', 'Installer.cs', 'UpdateInstaller.cs') |
        ForEach-Object { Join-Path $project $_ }
    & $compiler /nologo /codepage:65001 /target:exe /main:DesktopProfiles.GuiTests "/out:$guiTests" /r:System.Windows.Forms.dll /r:System.Drawing.dll @guiSources @storeSources (Join-Path $PSScriptRoot 'GuiTests.cs')
    if ($LASTEXITCODE -ne 0) { throw 'GUI smoke test compilation failed.' }
    # App discovery reads the Windows user's catalog. Exercise the visible picker on a clean runner.
    if ($env:RUNNER_ENVIRONMENT -eq 'github-hosted') {
        & $guiTests $scratch
        if ($LASTEXITCODE -ne 0) { throw "GUI smoke tests failed ($LASTEXITCODE)." }
    }
} finally {
    Remove-Item -LiteralPath $scratch -Recurse -Force
}
