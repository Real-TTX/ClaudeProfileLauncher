$ErrorActionPreference = 'Stop'
$source = Join-Path $PSScriptRoot 'DesktopProfiles.exe'
if (-not [IO.File]::Exists($source)) {
    & (Join-Path $PSScriptRoot 'Build.ps1')
}
$run = Start-Process -FilePath $source -ArgumentList '--install-quiet' -Wait -PassThru
if ($run.ExitCode -ne 0) {
    throw "Installation fehlgeschlagen (Code $($run.ExitCode)). Installieren.cmd zeigt die Fehlermeldung im Dialog."
}
Write-Host 'Du findest Desktop Profiles jetzt im Startmenü.'
