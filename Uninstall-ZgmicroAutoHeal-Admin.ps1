<#
.SYNOPSIS
    卸载 JBL USB 声卡睡眠唤醒自愈计划任务 (Zgmicro-USB-AutoReset) 并清理 %ProgramData%\ZgmicroSoftVol。
#>

$isAdmin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
if (-not $isAdmin) {
    Start-Process powershell.exe -Verb RunAs -ArgumentList "-NoProfile -ExecutionPolicy Bypass -File `"$PSCommandPath`""
    exit
}

$taskName = "Zgmicro-USB-AutoReset"
if (Get-ScheduledTask -TaskName $taskName -ErrorAction SilentlyContinue) {
    Unregister-ScheduledTask -TaskName $taskName -Confirm:$false
    Write-Host "已移除计划任务: $taskName" -ForegroundColor Green
} else {
    Write-Host "未检测到计划任务: $taskName" -ForegroundColor Yellow
}

$resetScriptDir = "$env:ProgramData\ZgmicroSoftVol"
if (Test-Path $resetScriptDir) {
    Remove-Item -Path $resetScriptDir -Recurse -Force
    Write-Host "已清理目录: $resetScriptDir" -ForegroundColor Green
}

Write-Host "卸载完成。" -ForegroundColor Green
Start-Sleep -Seconds 2
