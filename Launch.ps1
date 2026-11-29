# Windows PowerShell 5.1; process-local execution policy only.
# Arguments (for example --auto, --auto-preview, --close) are passed on to the program after the build.
$ErrorActionPreference = 'Stop'
# Only plain switches are passed on. PowerShell splits '--rounds:2' into '--rounds' and '2'; they are joined again as '--rounds=2'.
$appArgs = @()
for ($i = 0; $i -lt $args.Count; $i++) {
    $a = [string]$args[$i]
    if ($a -notmatch '^--[a-z-]+([:=][0-9]+)?$') { continue }
    if ($a -eq '--rounds' -and $i + 1 -lt $args.Count -and [string]$args[$i + 1] -match '^[0-9]+$') { $a = '--rounds=' + $args[$i + 1]; $i++ }
    $appArgs += $a
}
try {
    if (-not [Environment]::Is64BitOperatingSystem -or $env:PROCESSOR_ARCHITECTURE -eq 'ARM64') { throw 'Windows 10/11 Intel or AMD x64 is required.' }
    $principal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
    if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
        $ps = Join-Path $env:WINDIR 'System32\WindowsPowerShell\v1.0\powershell.exe'
        $arguments = '-NoProfile -ExecutionPolicy Bypass -File "' + $PSCommandPath + '"'
        foreach ($a in $appArgs) { $arguments += ' ' + $a }
        Start-Process -FilePath $ps -ArgumentList $arguments -Verb RunAs
        exit
    }
    $compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
    if (-not (Test-Path -LiteralPath $compiler)) { throw '.NET Framework 4.x C# compiler was not found. See README-KO.txt.' }
    if (-not (Test-Path -LiteralPath (Join-Path $PSScriptRoot 'src\DriverHelper.cs'))) { throw 'Extract the entire ZIP first (ZIP 파일을 먼저 모두 풀어 주세요). src\DriverHelper.cs is missing.' }
    $sources = @(Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot 'src') -Filter '*.cs' | ForEach-Object { $_.FullName })
    # version.txt names the build folder and is copied to build-stamp.txt after a successful build (Start.cmd compares the two).
    $versionFile = Join-Path $PSScriptRoot 'version.txt'
    $version = 'dev'
    if (Test-Path -LiteralPath $versionFile) { $v = ([IO.File]::ReadAllText($versionFile)).Trim(); if ($v -match '^[0-9A-Za-z.\-]{1,20}$') { $version = $v } }
    $output = Join-Path $env:LOCALAPPDATA ('SellingPointDriverHelper\Build-v' + $version)
    New-Item -ItemType Directory -Path $output -Force | Out-Null
    $test = Join-Path $output 'DriverHelper-SelfTest.exe'
    $app = Join-Path $output 'SellingPointDriverHelper.exe'
    $references = @('/r:System.dll','/r:System.Core.dll','/r:System.Drawing.dll','/r:System.Windows.Forms.dll','/r:System.Management.dll','/r:System.Runtime.Serialization.dll','/r:Microsoft.CSharp.dll','/r:System.IO.Compression.dll','/r:System.IO.Compression.FileSystem.dll')
    Write-Host 'Building and checking Driver Helper...'
    # /codepage:65001: source files are UTF-8 (Korean text) whatever the Windows language is.
    # Native tools run with ErrorActionPreference Continue: in Windows PowerShell 5.1 a line on stderr would otherwise end the script before the log is written.
    $ErrorActionPreference = 'Continue'
    $report = & $compiler /nologo /codepage:65001 /platform:x64 /target:exe /optimize+ "/out:$test" @references @sources 2>&1
    $ErrorActionPreference = 'Stop'
    $report | Out-File (Join-Path $output 'build-test.log') -Encoding utf8
    if ($LASTEXITCODE -ne 0) { throw ('Test build failed: ' + ($report -join "`n")) }
    $ErrorActionPreference = 'Continue'
    $report = & $test --self-test 2>&1
    $ErrorActionPreference = 'Stop'
    $report | Out-File (Join-Path $output 'self-test.log') -Encoding utf8
    if ($LASTEXITCODE -ne 0) { throw ('Self-test failed: ' + ($report -join "`n")) }
    # IMAGE_FILE_REMOVABLE_RUN_FROM_SWAP | IMAGE_FILE_NET_RUN_FROM_SWAP: when the program is started from a USB stick or a network share,
    # Windows first copies the whole program into the page file. A USB controller driver installed during the run can reset the USB bus;
    # the running program then keeps working instead of losing its own code pages (SDIO's manual warns about the same situation).
    function Set-RunFromSwap([string]$path) {
        $bytes = [IO.File]::ReadAllBytes($path)
        $pe = [BitConverter]::ToInt32($bytes, 0x3C)
        if ([BitConverter]::ToUInt32($bytes, $pe) -ne 0x00004550) { throw ('Not a PE file: ' + $path) }
        $at = $pe + 4 + 18
        $flags = [UInt16]([BitConverter]::ToUInt16($bytes, $at) -bor 0x0C00)
        $b = [BitConverter]::GetBytes($flags); $bytes[$at] = $b[0]; $bytes[$at + 1] = $b[1]
        [IO.File]::WriteAllBytes($path, $bytes)
    }
    $manifest = Join-Path $PSScriptRoot 'src\app.manifest'
    $ErrorActionPreference = 'Continue'
    $report = & $compiler /nologo /codepage:65001 /platform:x64 /target:winexe /optimize+ "/win32manifest:$manifest" "/out:$app" @references @sources 2>&1
    $ErrorActionPreference = 'Stop'
    $report | Out-File (Join-Path $output 'build-app.log') -Encoding utf8
    if ($LASTEXITCODE -ne 0) { throw ('Application build failed: ' + ($report -join "`n")) }
    Set-RunFromSwap $app
    # Prefer running from the program folder so database\ and offline-pack\ next to Start.cmd are used; fall back to the build folder.
    $target = Join-Path $PSScriptRoot 'SellingPointDriverHelper.exe'
    $copied = $false
    try {
        Copy-Item -LiteralPath $app -Destination $target -Force
        if (Test-Path -LiteralPath $versionFile) { Copy-Item -LiteralPath $versionFile -Destination (Join-Path $PSScriptRoot 'build-stamp.txt') -Force }
        $copied = $true
    } catch { }
    if ($copied) { if ($appArgs.Count -gt 0) { Start-Process -FilePath $target -ArgumentList $appArgs } else { Start-Process -FilePath $target } }
    else {
        # Read-only program folder: run from the build folder with a fresh copy of the database.
        $oldDb = Join-Path $output 'database'
        if (Test-Path -LiteralPath $oldDb) { Remove-Item -LiteralPath $oldDb -Recurse -Force }
        Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'database') -Destination $output -Recurse -Force
        if (Test-Path -LiteralPath (Join-Path $PSScriptRoot 'offline-pack')) { Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'offline-pack') -Destination $output -Recurse -Force }
        if ($appArgs.Count -gt 0) { Start-Process -FilePath $app -ArgumentList $appArgs } else { Start-Process -FilePath $app }
    }
} catch {
    Write-Host $_ -ForegroundColor Red
    Write-Host 'The application was not started. Copy this message or take a screenshot.'
    Read-Host 'Press Enter to close'
    exit 1
}
