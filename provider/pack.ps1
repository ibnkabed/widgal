# Builds the lock screen provider into provider\Widgal.msix and provider\Widgal.cer.
# Run with Windows PowerShell 5.1: New-SelfSignedCertificate lives there. The private key is
# deleted once the package is signed, like the app launchers; a new build gets a new certificate.
param([string]$Version = '')
# With no -Version, the next revision after the package's current one.
if (-not $Version -and -not (Test-Path "$PSScriptRoot\pkg\AppxManifest.xml")) { $Version = '1.0.0.0' }
if (-not $Version) {
    $now = ([xml](Get-Content -LiteralPath "$PSScriptRoot\pkg\AppxManifest.xml" -Raw -Encoding UTF8)).Package.Identity.Version
    $p = $now.Split('.'); $p[3] = [string]([int]$p[3] + 1); $Version = $p -join '.'
}
$ErrorActionPreference = 'Stop'
$here = $PSScriptRoot
$root = Split-Path $here
$kit = 'C:\Program Files (x86)\Windows Kits\10\bin\10.0.26100.0\x64'
$fw = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$python = "$env:LOCALAPPDATA\Programs\Python\Python312\python.exe"
if (-not (Test-Path $python)) { $python = "python" }

& $python -X utf8 "$root\tools\make_art.py" $Version
if ($LASTEXITCODE) { throw 'make_art failed' }

$rt = (Get-AppxPackage Microsoft.WidgetsPlatformRuntime | Select-Object -First 1).InstallLocation
Copy-Item -LiteralPath "$rt\Microsoft.Windows.Widgets.winmd" "$here\Microsoft.Windows.Widgets.winmd" -Force
& "$fw\csc.exe" /nologo /codepage:65001 /target:winexe /platform:x64 /optimize+ "/out:$here\pkg\WidgalProvider.exe" `
    "/r:$here\Microsoft.Windows.Widgets.winmd" '/r:C:\Program Files (x86)\Windows Kits\10\UnionMetadata\10.0.26100.0\Windows.winmd' `
    "/r:$fw\System.Runtime.dll" "/r:$fw\System.Runtime.InteropServices.WindowsRuntime.dll" "/r:$fw\System.Runtime.WindowsRuntime.dll" `
    /r:System.Core.dll /r:System.Web.Extensions.dll "$here\Provider.cs"
if ($LASTEXITCODE) { throw 'compile failed' }

$msix = "$here\Widgal.msix"
& "$kit\makeappx.exe" pack /o /d "$here\pkg" /p $msix | Select-Object -Last 1
if ($LASTEXITCODE) { throw 'makeappx failed' }

$cert = New-SelfSignedCertificate -Type CodeSigningCert -Subject 'CN=Widgal Widgets' -CertStoreLocation Cert:\CurrentUser\My `
    -KeyUsage DigitalSignature -HashAlgorithm SHA256 -NotAfter (Get-Date).AddYears(10) `
    -TextExtension @('2.5.29.37={text}1.3.6.1.5.5.7.3.3', '2.5.29.19={text}')
& "$kit\signtool.exe" sign /fd SHA256 /sha1 $cert.Thumbprint $msix | Select-Object -Last 1
$rc = $LASTEXITCODE
Export-Certificate -Cert $cert -FilePath "$here\Widgal.cer" | Out-Null
Remove-Item -LiteralPath "Cert:\CurrentUser\My\$($cert.Thumbprint)" -DeleteKey
if ($rc) { throw 'signtool failed' }
'packed: ' + $msix
