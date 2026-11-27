param(
    [ValidateSet('Start', 'Stop', 'Restart', 'EnableAutostart', 'DisableAutostart', 'Status')]
    [string]$Action = 'Start',
    [string]$Match = 'Zgmicro'
)

$ErrorActionPreference = 'Stop'

$RootDir      = Split-Path -Parent $MyInvocation.MyCommand.Path
$PortableExe  = Join-Path $RootDir 'ZgmicroSoftVol.exe'
$SourceBinExe = Join-Path $RootDir 'bin\ZgmicroSoftVol.exe'

if (Test-Path $PortableExe) {
    $ExePath = $PortableExe
} else {
    $ExePath = $SourceBinExe
    if (-not (Test-Path $ExePath)) {
        $BuildScript = Join-Path $RootDir 'Build-ZgmicroSoftVol.ps1'
        if (Test-Path $BuildScript) {
            & $BuildScript
        } else {
            throw "ZgmicroSoftVol.exe not found at $PortableExe or $SourceBinExe"
        }
    }
}

$ExtraArgs = if ($Match -and ($Match -ne 'Zgmicro')) { " --match `"$Match`"" } else { '' }

switch ($Action) {
    'Start' {
        $workDir = Split-Path -Parent $ExePath
        Invoke-CimMethod -ClassName Win32_Process -MethodName Create -Arguments @{
            CommandLine      = "`"$ExePath`"$ExtraArgs"
            CurrentDirectory = $workDir
        } | Out-Null
        Write-Host "ZgmicroSoftVol started: $ExePath"
    }
    'Stop' {
        & $ExePath --stop
        Start-Sleep -Milliseconds 500
        Get-Process -Name 'ZgmicroSoftVol' -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
        Write-Host "ZgmicroSoftVol stopped."
    }
    'Restart' {
        & $ExePath --stop
        Start-Sleep -Milliseconds 600
        Get-Process -Name 'ZgmicroSoftVol' -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
        $workDir = Split-Path -Parent $ExePath
        Invoke-CimMethod -ClassName Win32_Process -MethodName Create -Arguments @{
            CommandLine      = "`"$ExePath`"$ExtraArgs"
            CurrentDirectory = $workDir
        } | Out-Null
        Write-Host "ZgmicroSoftVol restarted."
    }
    'EnableAutostart' {
        if ($Match -and ($Match -ne 'Zgmicro')) {
            & $ExePath --match $Match --enable-autostart
        } else {
            & $ExePath --enable-autostart
        }
        Write-Host "Boot silent autostart enabled."
    }
    'DisableAutostart' {
        & $ExePath --disable-autostart
        Write-Host "Boot silent autostart disabled."
    }
    'Status' {
        $proc = Get-Process -Name 'ZgmicroSoftVol' -ErrorAction SilentlyContinue
        $auto = $null -ne (Get-ItemProperty -Path 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' -Name 'ZgmicroSoftVol' -ErrorAction SilentlyContinue)
        $heal = $null -ne (Get-ScheduledTask -TaskName 'Zgmicro-USB-AutoReset' -ErrorAction SilentlyContinue)
        Write-Host ("Running: {0} | BootAutostart: {1} | UsbAutoHealTask: {2}" -f [bool]$proc, $auto, $heal)
    }
}
