param([Parameter(Mandatory)][string]$OutputDirectory)

$ErrorActionPreference = 'Stop'
$fileVersion = [Diagnostics.FileVersionInfo]::GetVersionInfo((Join-Path $OutputDirectory 'DesktopProfiles.exe'))
$version = '{0}.{1}.{2}' -f $fileVersion.FileMajorPart, $fileVersion.FileMinorPart, $fileVersion.FileBuildPart
$msi = Join-Path $OutputDirectory 'ClaudeProfileLauncher.msi'

function Invoke-Wix([string[]]$WixArguments) {
    & dotnet tool run wix -- @WixArguments
    if ($LASTEXITCODE -ne 0) { throw "WiX failed ($LASTEXITCODE): $($WixArguments -join ' ')" }
}

Push-Location -LiteralPath $PSScriptRoot
try {
    & dotnet tool restore
    if ($LASTEXITCODE -ne 0) { throw 'Could not restore the pinned WiX tool. Install .NET SDK 9 or later and run the build again.' }
    $extension = 'WixToolset.BootstrapperApplications.wixext/5.0.2'
    Invoke-Wix @('extension', 'add', $extension)

    $common = @('build', '-arch', 'x86', '-pdbtype', 'none', '-d', "Version=$version", '-b', $OutputDirectory)
    Invoke-Wix ($common + @('Product.wxs', '-o', $msi))
    Invoke-Wix ($common + @('Setup.wxs', '-ext', $extension,
        '-o', (Join-Path $OutputDirectory 'ClaudeProfileLauncher-Setup.exe')))
} finally {
    Pop-Location
    [IO.File]::Delete($msi)
}
