$ErrorActionPreference = 'Stop'
if ($env:RUNNER_ENVIRONMENT -ne 'github-hosted') {
    throw 'This installation test requires a disposable GitHub-hosted Windows runner.'
}

$project = Split-Path -Parent $PSScriptRoot
$setup = Join-Path $project 'dist\DesktopProfiles-Setup.exe'
$installDir = Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'Programs\DesktopProfiles'
$link = Join-Path ([Environment]::GetFolderPath('Programs')) 'Desktop Profiles.lnk'
$store = Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'DesktopProfiles'
if ((Test-Path -LiteralPath $installDir) -or (Test-Path -LiteralPath $link) -or (Test-Path -LiteralPath $store)) {
    throw 'The smoke test requires an empty user installation and profile store.'
}
$gui = Join-Path $installDir 'DesktopProfiles.exe'
$cli = Join-Path $installDir 'desktop-profiles.exe'
$version = [Diagnostics.FileVersionInfo]::GetVersionInfo($setup).FileVersion

function User-PathEntries {
    $current = [Environment]::GetEnvironmentVariable('Path', 'User')
    if ($current) {
        foreach ($entry in $current -split ';') {
            if ($entry) { [Environment]::ExpandEnvironmentVariables($entry).Trim('"').TrimEnd('\') }
        }
    }
}

function Run-Setup([string]$Operation) {
    $log = Join-Path $env:RUNNER_TEMP ("DesktopProfiles-" + $Operation + ".log")
    $result = Start-Process -FilePath $setup -ArgumentList "/$Operation /quiet /norestart /log `"$log`"" -PassThru -Wait
    if ($result.ExitCode -ne 0) {
        if (Test-Path -LiteralPath $log) { Get-Content -LiteralPath $log -Tail 36 | Out-Host }
        throw "Setup /$Operation failed ($($result.ExitCode))."
    }
}

# Version 1.0 was an unmanaged EXE and a per-user Start menu shortcut.
$null = [IO.Directory]::CreateDirectory($installDir)
$legacy = Join-Path $env:RUNNER_TEMP 'DesktopProfilesLegacy.cs'
[IO.File]::WriteAllText($legacy, '[assembly:System.Reflection.AssemblyFileVersion("1.0.0.0")] class Legacy { static void Main() {} }')
& "$env:WINDIR\Microsoft.NET\Framework\v4.0.30319\csc.exe" /nologo /target:winexe "/out:$gui" $legacy
if ($LASTEXITCODE -ne 0) { throw 'Could not prepare the version 1.0 upgrade fixture.' }
$shell = New-Object -ComObject WScript.Shell
$legacyLink = $shell.CreateShortcut($link)
$legacyLink.TargetPath = $gui
$legacyLink.Save()

$null = [IO.Directory]::CreateDirectory($store)
$marker = Join-Path $store 'existing-profile.txt'
[IO.File]::WriteAllText($marker, 'preserve this profile')
$before = @(User-PathEntries)
Run-Setup 'install'
try {
    foreach ($path in @($gui, $cli)) {
        $built = Join-Path $project ([IO.Path]::GetFileName($path))
        if ((Get-FileHash -LiteralPath $path).Hash -ne (Get-FileHash -LiteralPath $built).Hash) {
            throw "Installed executable differs from the release: $path"
        }
    }
    $actualVersion = & $cli --version
    if ($LASTEXITCODE -ne 0 -or $actualVersion -ne $version) { throw "Unexpected CLI version: $actualVersion." }
    if (-not (Test-Path -LiteralPath $link) -or $shell.CreateShortcut($link).TargetPath -ne $gui) {
        throw 'Incorrect Start menu shortcut.'
    }
    $afterInstall = @(User-PathEntries)
    if ($afterInstall -notcontains $installDir) { throw 'The CLI directory is missing from the user PATH.' }
    foreach ($old in $before) { if ($afterInstall -notcontains $old) { throw "User PATH lost $old." } }
} finally {
    Run-Setup 'uninstall'
}

foreach ($path in @($gui, $cli, $link)) {
    if (Test-Path -LiteralPath $path) { throw "Uninstall left $path behind." }
}
$afterRemove = @(User-PathEntries)
if ($afterRemove -contains $installDir) { throw 'Uninstall left the CLI directory in the user PATH.' }
foreach ($old in $before) { if ($afterRemove -notcontains $old) { throw "Uninstall removed $old from PATH." } }
if ([IO.File]::ReadAllText($marker) -ne 'preserve this profile') { throw 'Existing profile data changed.' }
Write-Host 'Passed: upgrade, installed binaries, CLI version, Start menu, PATH, uninstall and profile retention.'
