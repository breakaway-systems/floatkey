<#
.SYNOPSIS
    Removes the per-user FloatKey installation.

.DESCRIPTION
    Stops FloatKey if it is running from the install folder, then removes the install folder,
    the Start menu shortcut, the Installed apps entry and the "start at sign-in" Run value.
    If FloatKey set "Show the touch keyboard" to Never, the previous setting is put back.
    Your settings in %APPDATA%\FloatKey are kept unless -RemoveConfig is given.

.PARAMETER RemoveConfig
    Also delete %APPDATA%\FloatKey (config.json and logs).
#>
[CmdletBinding()]
param(
    [switch]$RemoveConfig
)

$ErrorActionPreference = 'Stop'

$installDir   = Join-Path $env:LOCALAPPDATA 'Programs\FloatKey'
$exePath      = Join-Path $installDir 'FloatKey.exe'
$shortcut     = Join-Path $env:APPDATA 'Microsoft\Windows\Start Menu\Programs\FloatKey.lnk'
$uninstallKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\FloatKey'
$runKey       = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
$configDir    = Join-Path $env:APPDATA 'FloatKey'

# This script may itself live in the install folder; don't hold it open as the working directory.
Set-Location -Path $env:TEMP

# 1. Stop the installed copy only.
$target = [IO.Path]::GetFullPath($exePath)
Get-Process -Name FloatKey -ErrorAction SilentlyContinue | Where-Object {
    $_.Path -and ([IO.Path]::GetFullPath($_.Path) -ieq $target)
} | ForEach-Object {
    Write-Host "Stopping FloatKey (PID $($_.Id))..."
    Stop-Process -Id $_.Id -Force
    $_.WaitForExit(5000) | Out-Null
}

# 2. Start at sign-in.
if (Get-ItemProperty -Path $runKey -Name FloatKey -ErrorAction SilentlyContinue) {
    Remove-ItemProperty -Path $runKey -Name FloatKey
}

# 2b. "Show the touch keyboard", if FloatKey set it to Never. Read before any -RemoveConfig deletion.
#     Only put back while it is still Never, so a choice made since in Windows Settings is kept.
$tipKey   = 'HKCU:\Software\Microsoft\TabletTip\1.7'
$tipValue = 'TouchKeyboardTapInvoke'
$configFile = Join-Path $configDir 'config.json'
if ((Test-Path $configFile) -and (Get-Item $configFile).Length -le 1MB) {
    $restore = $null
    try {
        $cfg = Get-Content -Raw -Path $configFile | ConvertFrom-Json
        $restore = $cfg.PSObject.Properties | Where-Object { $_.Name -ieq 'touchKeyboardRestore' } | Select-Object -First 1
    } catch {
        Write-Warning "Could not read $configFile; the touch keyboard setting was left as it is."
    }
    if ($restore -and $restore.Value) {
        $current = (Get-ItemProperty -Path $tipKey -Name $tipValue -ErrorAction SilentlyContinue).$tipValue
        if ($null -ne $current -and $current -eq 0) {
            $previous = ($restore.Value.PSObject.Properties | Where-Object { $_.Name -ieq 'previous' } | Select-Object -First 1).Value
            # The remembered value comes from config.json; only write one Windows defines (0, 1 or 2).
            if ("$previous" -match '^[012]$') {
                Set-ItemProperty -Path $tipKey -Name $tipValue -Value ([int]"$previous") -Type DWord
            } else {
                Remove-ItemProperty -Path $tipKey -Name $tipValue
            }
            Write-Host 'Restored the touch keyboard setting.'
        }
    }
}

# 3. Shortcut and Installed apps entry.
if (Test-Path $shortcut) { Remove-Item -Force $shortcut }
if (Test-Path $uninstallKey) { Remove-Item -Recurse -Force $uninstallKey }

# 4. Program files.
if (Test-Path $installDir) { Remove-Item -Recurse -Force $installDir }

# 5. Settings, only when asked.
if ($RemoveConfig -and (Test-Path $configDir)) {
    Remove-Item -Recurse -Force $configDir
    Write-Host "Removed settings in $configDir"
}

Write-Host 'FloatKey has been uninstalled.'
