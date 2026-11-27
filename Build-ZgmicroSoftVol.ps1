$ErrorActionPreference = 'Stop'

$RootDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$BinDir  = Join-Path $RootDir 'bin'
New-Item -ItemType Directory -Path $BinDir -Force | Out-Null

$OutExe = Join-Path $BinDir 'ZgmicroSoftVol.exe'
$SrcCs  = Join-Path $RootDir 'ZgmicroSoftVol.cs'

# Only stop a running process if it is running from the exact output path being overwritten
if (Test-Path $OutExe) {
    $resolvedOut = (Resolve-Path -LiteralPath $OutExe).Path
    $matching = Get-Process -Name 'ZgmicroSoftVol' -ErrorAction SilentlyContinue | Where-Object {
        try { $_.Path -and ([string]::Equals($_.Path, $resolvedOut, [StringComparison]::OrdinalIgnoreCase)) } catch { $false }
    }
    if ($matching) {
        try { & $OutExe --stop | Out-Null } catch {}
        Start-Sleep -Milliseconds 600
        $matching | Stop-Process -Force -ErrorAction SilentlyContinue
        Start-Sleep -Milliseconds 250
    }
}

$FwDir  = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319'
$CscExe = Join-Path $FwDir 'csc.exe'
if (-not (Test-Path $CscExe)) {
    throw "Could not find .NET Framework 4.x compiler at $CscExe"
}

# Use a UTF-8 csc.exe response file (.rsp) + /codepage:65001 so compilation is identical across PowerShell 5.1, pwsh 7, and English GitHub Actions runners
$RspLines = @(
    '/nologo',
    '/codepage:65001',
    '/optimize+',
    '/platform:x64',
    '/target:winexe',
    "/out:`"$OutExe`"",
    "/r:`"$(Join-Path $FwDir 'System.Windows.Forms.dll')`"",
    "/r:`"$(Join-Path $FwDir 'System.Drawing.dll')`"",
    "`"$SrcCs`""
)

$TmpRsp = Join-Path ([System.IO.Path]::GetTempPath()) ("zgmicro-csc-" + [Guid]::NewGuid().ToString('N') + ".rsp")
try {
    [System.IO.File]::WriteAllLines($TmpRsp, $RspLines, [System.Text.Encoding]::UTF8)
    Write-Host "Compiling ZgmicroSoftVol.exe (x64) ..."
    & $CscExe "@$TmpRsp"
    if ($LASTEXITCODE -ne 0) {
        throw "csc.exe failed with exit code $LASTEXITCODE"
    }
} finally {
    if (Test-Path $TmpRsp) { Remove-Item $TmpRsp -Force -ErrorAction SilentlyContinue }
}

$fi = Get-Item -LiteralPath $OutExe
Write-Host ("Build succeeded: {0} ({1:N0} bytes)" -f $fi.FullName, $fi.Length)
