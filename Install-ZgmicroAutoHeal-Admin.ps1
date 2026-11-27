<#
.SYNOPSIS
    一键修复 JBL Flip 6 (Zgmicro AUDIO) 睡眠唤醒 / 重启后 USB 芯片假死无声问题，并配置开机/唤醒永久自动软重置（只需管理员权限运行一次）。
#>
param(
    [string]$HardwareIdPattern = '^USB\\VID_0AC8&PID_9628\\'
)

$isAdmin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
if (-not $isAdmin) {
    Write-Host "正在请求管理员权限以软重置 JBL USB 声卡并注册睡眠唤醒自动恢复服务..." -ForegroundColor Yellow
    Start-Process powershell.exe -Verb RunAs -ArgumentList "-NoProfile -ExecutionPolicy Bypass -File `"$PSCommandPath`" -HardwareIdPattern `"$HardwareIdPattern`""
    exit
}

Write-Host "[1/3] 关闭当前电源计划的「USB 选择性暂停」，防止睡眠/空闲切电导致 JBL USB 声卡假死..." -ForegroundColor Cyan
powercfg /setacvalueindex SCHEME_CURRENT 2a737441-1930-4402-8d77-b2bebba308a3 48e6b7a6-50f5-4782-a5d4-53bb8f07e226 0
powercfg /setdcvalueindex SCHEME_CURRENT 2a737441-1930-4402-8d77-b2bebba308a3 48e6b7a6-50f5-4782-a5d4-53bb8f07e226 0
powercfg /setactive SCHEME_CURRENT

Write-Host "[2/3] 创建后台静默软重置脚本并注册 SYSTEM 级开机/睡眠唤醒自愈任务 (Zgmicro-USB-AutoReset)..." -ForegroundColor Cyan
$resetScriptDir = "$env:ProgramData\ZgmicroSoftVol"
New-Item -ItemType Directory -Path $resetScriptDir -Force | Out-Null
$resetPs1 = Join-Path $resetScriptDir "Reset-ZgmicroUsb.ps1"

$resetCode = @"
Get-PnpDevice -PresentOnly -ErrorAction SilentlyContinue | Where-Object { `$_.InstanceId -match '$HardwareIdPattern' } | ForEach-Object {
    & pnputil.exe /restart-device "`$(`$_.InstanceId)" | Out-Null
}
"@
$resetCode | Set-Content -Path $resetPs1 -Encoding UTF8

$taskName = "Zgmicro-USB-AutoReset"
$taskXml = @"
<?xml version="1.0" encoding="UTF-16"?>
<Task version="1.3" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
  <RegistrationInfo>
    <Description>开机、睡眠唤醒或 ZgmicroSoftVol 检测到声卡假死时，自动软重启 JBL Flip 6 (VID_0AC8&amp;PID_9628) USB 设备恢复声音</Description>
  </RegistrationInfo>
  <Triggers>
    <BootTrigger>
      <Enabled>true</Enabled>
      <Delay>PT6S</Delay>
    </BootTrigger>
    <EventTrigger>
      <Enabled>true</Enabled>
      <Subscription>&lt;QueryList&gt;&lt;Query Id="0" Path="System"&gt;&lt;Select Path="System"&gt;*[System[Provider[@Name='Microsoft-Windows-Power-Troubleshooter'] and EventID=1]] or *[System[Provider[@Name='Microsoft-Windows-Kernel-Power'] and EventID=107]]&lt;/Select&gt;&lt;/Query&gt;&lt;/QueryList&gt;</Subscription>
      <Delay>PT3S</Delay>
    </EventTrigger>
  </Triggers>
  <Principals>
    <Principal id="Author">
      <UserId>S-1-5-18</UserId>
      <RunLevel>HighestAvailable</RunLevel>
    </Principal>
  </Principals>
  <Settings>
    <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
    <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
    <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
    <AllowHardTerminate>true</AllowHardTerminate>
    <StartWhenAvailable>true</StartWhenAvailable>
    <ExecutionTimeLimit>PT1M</ExecutionTimeLimit>
  </Settings>
  <Actions Context="Author">
    <Exec>
      <Command>powershell.exe</Command>
      <Arguments>-NoProfile -WindowStyle Hidden -ExecutionPolicy Bypass -File "$resetPs1"</Arguments>
    </Exec>
  </Actions>
</Task>
"@

Register-ScheduledTask -TaskName $taskName -Xml $taskXml -User "SYSTEM" -Force | Out-Null

# 授予普通登录用户 (Authenticated Users) 免 UAC 触发该自愈任务的权限，供 ZgmicroSoftVol 自动调用
$svc = New-Object -ComObject "Schedule.Service"
$svc.Connect()
$rootFolder = $svc.GetFolder("\")
$regTask = $rootFolder.GetTask($taskName)
$sddl = $regTask.GetSecurityDescriptor(0xF)
if ($sddl -notmatch '\(A;;[^;]*GX[^;]*;;;AU\)') {
    $regTask.SetSecurityDescriptor($sddl + "(A;;GRGX;;;AU)", 0)
}

Write-Host "[3/3] 正在立即软重启 JBL USB 声卡恢复声音（无需拔插数据线）..." -ForegroundColor Cyan
Start-ScheduledTask -TaskName $taskName
Start-Sleep -Seconds 3

Write-Host "`n修复完成！现在声音已恢复，且今后睡眠唤醒或开机都会自动软重置防假死。" -ForegroundColor Green
Start-Sleep -Seconds 2
