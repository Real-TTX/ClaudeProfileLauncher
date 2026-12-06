$ErrorActionPreference = 'Stop'
if ($env:RUNNER_ENVIRONMENT -ne 'github-hosted') {
    throw 'This installation test requires a disposable GitHub-hosted Windows runner.'
}

$project = Split-Path -Parent $PSScriptRoot
$setup = Join-Path $project 'dist\DesktopProfiles-Setup.exe'
$installDir = Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'Programs\DesktopProfiles'
$link = Join-Path ([Environment]::GetFolderPath('Programs')) 'Desktop Profiles.lnk'
$store = Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'DesktopProfiles'
$legacyClaude = Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'ClaudeKonten'
if ((Test-Path -LiteralPath $installDir) -or (Test-Path -LiteralPath $link) -or
    (Test-Path -LiteralPath $store) -or (Test-Path -LiteralPath $legacyClaude)) {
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

function Run-Setup([string]$InstallerPath, [string]$Operation) {
    $build = [Diagnostics.FileVersionInfo]::GetVersionInfo($InstallerPath).FileVersion
    $log = Join-Path $env:RUNNER_TEMP ("DesktopProfiles-" + $build + "-" + $Operation + ".log")
    $result = Start-Process -FilePath $InstallerPath -ArgumentList "/$Operation /quiet /norestart /log `"$log`"" -PassThru -Wait
    if ($result.ExitCode -ne 0) {
        if (Test-Path -LiteralPath $log) { Get-Content -LiteralPath $log -Tail 36 | Out-Host }
        throw "Setup /$Operation failed ($($result.ExitCode))."
    }
}

function Close-Picker([Diagnostics.Process]$Picker) {
    if ($Picker.HasExited) { return }
    if (-not $Picker.WaitForInputIdle(15000)) { throw 'The installed picker did not become ready.' }
    $deadline = [DateTime]::UtcNow.AddSeconds(10)
    while ($Picker.MainWindowHandle -eq [IntPtr]::Zero -and [DateTime]::UtcNow -lt $deadline) {
        Start-Sleep -Milliseconds 100
        $Picker.Refresh()
    }
    if (-not $Picker.CloseMainWindow() -or -not $Picker.WaitForExit(15000)) {
        throw 'The installed picker did not exit when its window was closed.'
    }
}

function Update-RunningPicker {
    $stage = Join-Path (Join-Path $store 'Updates') ([guid]::NewGuid().ToString('N'))
    $null = [IO.Directory]::CreateDirectory($stage)
    $helper = Join-Path $stage 'DesktopProfiles.Update.exe'
    $stagedSetup = Join-Path $stage 'DesktopProfiles-Setup.exe'
    [IO.File]::Copy($gui, $helper)
    [IO.File]::Copy($setup, $stagedSetup)
    $digest = (Get-FileHash -LiteralPath $stagedSetup -Algorithm SHA256).Hash
    $old = [Diagnostics.Process]::Start($gui)
    try {
        if (-not $old.WaitForInputIdle(15000)) { throw 'The version 1.2 picker did not start.' }
        $arguments = '--apply-update {0} {1} {2} {3}' -f $old.Id, $old.StartTime.ToUniversalTime().Ticks, $version, $digest
        $handoff = Start-Process -FilePath $helper -ArgumentList $arguments -WorkingDirectory $stage -WindowStyle Hidden -PassThru
        try {
            if ($handoff.WaitForExit(1200) -or $old.HasExited -or (& $cli --version) -ne '1.2.0') {
                throw 'The update helper did not wait for the version 1.2 picker.'
            }
            Close-Picker $old
            if (-not $handoff.WaitForExit(180000) -or $handoff.ExitCode -ne 0) {
                throw 'The update helper did not complete successfully.'
            }
        } finally {
            if (-not $handoff.HasExited) { $handoff.Kill(); $handoff.WaitForExit() }
            $handoff.Dispose()
        }
        $deadline = [DateTime]::UtcNow.AddSeconds(10)
        do {
            $reopened = @(Get-Process -Name DesktopProfiles -ErrorAction SilentlyContinue |
                Where-Object { $_.Id -ne $old.Id -and $_.Path -eq $gui })
            if ($reopened.Count -gt 0) { break }
            Start-Sleep -Milliseconds 100
        } while ([DateTime]::UtcNow -lt $deadline)
        if ($reopened.Count -ne 1) { throw 'The update did not reopen exactly one installed picker.' }
        try { Close-Picker $reopened[0] } finally { $reopened[0].Dispose() }
        if (Test-Path -LiteralPath $stagedSetup) { throw 'The applied setup was left behind.' }
    } finally {
        if (-not $old.HasExited) { $old.Kill(); $old.WaitForExit() }
        $old.Dispose()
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

# The 1.2 fixture is the published bundle, pinned to its release digest.
$previousSetup = Join-Path $env:RUNNER_TEMP 'DesktopProfiles-1.2.0-Setup.exe'
$previousUrl = 'https://github.com/Real-TTX/DesktopProfiles/releases/download/v1.2.0/DesktopProfiles-Setup.exe'
& curl.exe --fail --silent --show-error --location --retry 3 --output $previousSetup $previousUrl
if ($LASTEXITCODE -ne 0) { throw 'Could not download the version 1.2.0 installer fixture.' }
if ((Get-FileHash -LiteralPath $previousSetup -Algorithm SHA256).Hash -ne
    'ecd3891024d3f0824fd7d2d988316a8f229c009ddbb7df7f669e9ae5cb8b0dd1') {
    throw 'The downloaded 1.2.0 installer has an unexpected digest.'
}
Run-Setup $previousSetup 'install'
$previousVersion = & $cli --version
if ($LASTEXITCODE -ne 0 -or $previousVersion -ne '1.2.0') { throw 'The previous release was not installed.' }
$accountName = 'Upgrade fixture'
$accountId = & $cli add edge $accountName
if ($LASTEXITCODE -ne 0 -or $accountId -notmatch '^[0-9a-f]{32}$') { throw 'The version 1.2 CLI did not create an account.' }
$accountRecord = @(Get-ChildItem -LiteralPath $store -Filter ($accountId + '.txt') -File -Recurse)
if ($accountRecord.Count -ne 1) { throw 'Expected a single saved account record.' }
$claudeLabel = 'Claude upgrade fixture'
$oldDesktopId = & $cli add claude $claudeLabel
if ($LASTEXITCODE -ne 0) { throw 'Could not create the old Claude Desktop account.' }
$oldCliId = & $cli add claude-code $claudeLabel
if ($LASTEXITCODE -ne 0 -or $oldDesktopId -eq $oldCliId) { throw 'Expected different legacy Claude target IDs.' }
Update-RunningPicker
try {
    foreach ($path in @($gui, $cli)) {
        $built = Join-Path $project ([IO.Path]::GetFileName($path))
        if ((Get-FileHash -LiteralPath $path).Hash -ne (Get-FileHash -LiteralPath $built).Hash) {
            throw "Installed executable differs from the release: $path"
        }
    }
    $actualVersion = & $cli --version
    if ($LASTEXITCODE -ne 0 -or $actualVersion -ne $version) { throw "Unexpected CLI version: $actualVersion." }
    $accounts = @(& $cli profiles edge)
    if ($LASTEXITCODE -ne 0 -or $accounts -notcontains ($accountId + "`t" + $accountName)) {
        throw 'The account saved in version 1.2 is missing after the update.'
    }
    foreach ($target in @('claude', 'claude-code')) {
        $id = if ($target -eq 'claude') { $oldDesktopId } else { $oldCliId }
        $records = @(& $cli profiles $target)
        if ($LASTEXITCODE -ne 0 -or $records -notcontains ($id + "`t" + $claudeLabel) -or $records.Count -ne 3) {
            throw "Expected one default and one shared Claude account with the original $target ID."
        }
    }
    if (-not (Test-Path -LiteralPath $link) -or $shell.CreateShortcut($link).TargetPath -ne $gui) {
        throw 'Incorrect Start menu shortcut.'
    }
    $afterInstall = @(User-PathEntries)
    if (@($afterInstall | Where-Object { $_ -eq $installDir }).Count -ne 1) { throw 'Expected one CLI directory in the user PATH.' }
    foreach ($old in $before) { if ($afterInstall -notcontains $old) { throw "User PATH lost $old." } }
} finally {
    Run-Setup $setup 'uninstall'
}

foreach ($path in @($gui, $cli, $link)) {
    if (Test-Path -LiteralPath $path) { throw "Uninstall left $path behind." }
}
$afterRemove = @(User-PathEntries)
if ($afterRemove -contains $installDir) { throw 'Uninstall left the CLI directory in the user PATH.' }
foreach ($old in $before) { if ($afterRemove -notcontains $old) { throw "Uninstall removed $old from PATH." } }
if ([IO.File]::ReadAllText($marker) -ne 'preserve this profile') { throw 'Existing profile data changed.' }
if ([IO.File]::ReadAllText($accountRecord[0].FullName) -ne $accountName) { throw 'Uninstall changed the saved account.' }
Write-Host 'Passed: legacy install, running-picker handoff, MSI upgrade and relaunch, GUI/CLI versions, Start menu, PATH, uninstall and profile retention.'
