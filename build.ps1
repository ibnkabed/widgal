# Builds bin\Widgal.exe with the C# compiler that ships with Windows, so nothing needs installing.
# Everything Widgal needs travels inside the one exe: its icons, the iPhone feed's Worker code and, when
# provider\pack.ps1 has made them, the optional lock screen package and its certificate.
# -Check only proves the source compiles, into a temporary file.
param([switch]$Check)
$ErrorActionPreference = 'Stop'
$here = $PSScriptRoot
$fw = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$csc = "$fw\csc.exe"
$meta = "$env:WINDIR\System32\WinMetadata"
$refs = '/r:System.dll', '/r:System.Core.dll', '/r:System.Drawing.dll', '/r:System.Windows.Forms.dll', '/r:System.Management.dll',
    '/r:System.Web.Extensions.dll', '/r:System.Security.dll', '/r:System.IO.Compression.dll', '/r:System.IO.Compression.FileSystem.dll',
    "/r:$fw\WPF\UIAutomationClient.dll", "/r:$fw\WPF\UIAutomationTypes.dll", "/r:$fw\WPF\WindowsBase.dll",
    "/r:$meta\Windows.UI.winmd", "/r:$meta\Windows.Data.winmd", "/r:$meta\Windows.Foundation.winmd", "/r:$meta\Windows.Devices.winmd",
    "/r:$fw\System.Runtime.WindowsRuntime.dll", "/r:$fw\System.Runtime.dll"
$res = @("/resource:$here\worker\src\index.js,worker.js")
foreach ($f in 'Widgal.ico', 'Widgal-tray.ico', 'Widgal-tray-blue.ico', 'Widgal-tray-orange.ico', 'Widgal-tray-red.ico') {
    if (Test-Path "$here\assets\$f") { $res += "/resource:$here\assets\$f,$f" }
}
foreach ($f in 'Widgal.msix', 'Widgal.cer') {
    if (Test-Path "$here\provider\$f") { $res += "/resource:$here\provider\$f,lock-$f" }
}
$icon = @()
if (Test-Path "$here\assets\Widgal.ico") { $icon = @("/win32icon:$here\assets\Widgal.ico") }
New-Item -ItemType Directory -Force "$here\bin" | Out-Null
$exe = "$here\bin\Widgal.exe"
$new = if ($Check) { Join-Path $env:TEMP "Widgal-check-$PID.exe" } else { "$here\bin\Widgal.new.exe" }
if (-not $Check) {
    # A changed source never gets the version of the last Release (skipped where Python or the Git history is missing).
    if (Get-Command python -ErrorAction SilentlyContinue) {
        python "$here\ci\version_guard.py" build Windows
        if ($LASTEXITCODE -eq 1) { exit 1 }
    }
}
$src = Get-ChildItem "$here\src\*.cs" | ForEach-Object FullName
& $csc /nologo /codepage:65001 /target:winexe /platform:x64 /optimize+ $refs @res "/win32manifest:$here\src\Widgal.manifest" @icon "/out:$new" $src
if ($LASTEXITCODE) { Remove-Item $new -ErrorAction SilentlyContinue; 'FAIL does not compile'; exit 1 }
if ($Check) { Remove-Item $new; 'OK compiles'; exit 0 }
# A running Widgal keeps its exe locked: the running copy steps aside and the new one starts on the next open.
Get-Item "$exe.old*" -ErrorAction SilentlyContinue | Remove-Item -ErrorAction SilentlyContinue
try { Move-Item $new $exe -Force }
catch {
    $old = "$exe.old"
    for ($i = 2; Test-Path $old; $i++) { $old = "$exe.old$i" }
    Move-Item $exe $old -Force
    Move-Item $new $exe
}
'built: ' + $exe
