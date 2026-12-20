<#
.SYNOPSIS
    Installs FloatKey for the current user (no admin rights needed).

.DESCRIPTION
    Publishes FloatKey (framework-dependent, win-x64, single file), copies it to
    %LOCALAPPDATA%\Programs\FloatKey, adds a Start menu shortcut so it shows up in Windows Search,
    and registers it under Settings > Installed apps. Running it again upgrades in place.
    Requires the .NET 8 SDK to build and the .NET 8 Desktop Runtime to run.

.PARAMETER Launch
    Start FloatKey after installing.

.PARAMETER Dotnet
    Path to dotnet.exe if it is not on PATH.
#>
[CmdletBinding()]
param(
    [switch]$Launch,
    [string]$Dotnet = 'dotnet'
)

$ErrorActionPreference = 'Stop'

$repoRoot   = Split-Path -Parent $PSScriptRoot
$project    = Join-Path $repoRoot 'src\FloatKey\FloatKey.csproj'
$installDir = Join-Path $env:LOCALAPPDATA 'Programs\FloatKey'
$exePath    = Join-Path $installDir 'FloatKey.exe'
$startMenu  = Join-Path $env:APPDATA 'Microsoft\Windows\Start Menu\Programs'
$shortcut   = Join-Path $startMenu 'FloatKey.lnk'
$uninstallKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\FloatKey'

if (-not (Test-Path $project)) { throw "Project not found: $project" }

# 1. Publish to a temporary folder.
$staging = Join-Path ([IO.Path]::GetTempPath()) ('FloatKey-publish-' + [guid]::NewGuid().ToString('N'))
Write-Host "Publishing FloatKey..."
& $Dotnet publish $project -c Release -r win-x64 --self-contained false `
    -p:PublishSingleFile=true -p:DebugType=None -o $staging
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed with exit code $LASTEXITCODE." }
if (-not (Test-Path (Join-Path $staging 'FloatKey.exe'))) { throw "Publish did not produce FloatKey.exe." }

# 2. Stop an installed FloatKey that is running from the install folder (and only that one).
$target = [IO.Path]::GetFullPath($exePath)
Get-Process -Name FloatKey -ErrorAction SilentlyContinue | Where-Object {
    $_.Path -and ([IO.Path]::GetFullPath($_.Path) -ieq $target)
} | ForEach-Object {
    Write-Host "Stopping installed FloatKey (PID $($_.Id))..."
    Stop-Process -Id $_.Id -Force
    $_.WaitForExit(5000) | Out-Null
}

# 3. Copy into place, with the uninstaller next to the exe.
New-Item -ItemType Directory -Force -Path $installDir | Out-Null
Copy-Item -Path (Join-Path $staging '*') -Destination $installDir -Recurse -Force
Copy-Item -Path (Join-Path $PSScriptRoot 'uninstall.ps1') -Destination $installDir -Force
Remove-Item -Recurse -Force $staging

# 4. Start menu shortcut (makes it findable in Windows Search).
New-Item -ItemType Directory -Force -Path $startMenu | Out-Null
$shell = New-Object -ComObject WScript.Shell
$link = $shell.CreateShortcut($shortcut)
$link.TargetPath = $exePath
$link.WorkingDirectory = $installDir
$link.IconLocation = "$exePath,0"
$link.Description = 'Floating touch button that replaces hotkeys'
$link.Save()

# 5. Settings > Installed apps entry.
$fileVersion = [Version](Get-Item $exePath).VersionInfo.FileVersion
$displayVersion = '{0}.{1}.{2}' -f $fileVersion.Major, $fileVersion.Minor, $fileVersion.Build
$sizeKb = [int]((Get-ChildItem $installDir -Recurse -File | Measure-Object Length -Sum).Sum / 1KB)
$uninstallCmd = 'powershell.exe -NoProfile -ExecutionPolicy Bypass -File "{0}"' -f (Join-Path $installDir 'uninstall.ps1')

New-Item -Path $uninstallKey -Force | Out-Null
Set-ItemProperty -Path $uninstallKey -Name DisplayName     -Value 'FloatKey'
Set-ItemProperty -Path $uninstallKey -Name DisplayVersion  -Value $displayVersion
Set-ItemProperty -Path $uninstallKey -Name Publisher       -Value 'Breakaway Systems LLC'
Set-ItemProperty -Path $uninstallKey -Name DisplayIcon     -Value "$exePath,0"
Set-ItemProperty -Path $uninstallKey -Name InstallLocation -Value $installDir
Set-ItemProperty -Path $uninstallKey -Name UninstallString -Value $uninstallCmd
New-ItemProperty -Path $uninstallKey -Name NoModify      -Value 1 -PropertyType DWord -Force | Out-Null
New-ItemProperty -Path $uninstallKey -Name NoRepair      -Value 1 -PropertyType DWord -Force | Out-Null
New-ItemProperty -Path $uninstallKey -Name EstimatedSize -Value $sizeKb -PropertyType DWord -Force | Out-Null

Write-Host "FloatKey $displayVersion installed to $installDir"

if ($Launch) {
    Start-Process -FilePath $exePath -WorkingDirectory $installDir
}
