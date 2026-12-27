# Builds dist/Tributary-Setup.exe:  powershell -ExecutionPolicy Bypass -File tools/build-installer.ps1
# Needs Inno Setup 6:               winget install JRSoftware.InnoSetup --scope user
# The parameters are only for tools/installer-check.ps1.
param([string]$Suffix = '', [string]$Signal = '', [string]$More = '', [string]$WebKey = '', [string]$WebSetup = '')
$ErrorActionPreference = 'Stop'; Set-Location -LiteralPath (Split-Path $PSScriptRoot)
$iscc = "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe", "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe" | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
if (-not $iscc) { throw 'Inno Setup 6 is missing. Install it with: winget install JRSoftware.InnoSetup --scope user' }

# .NET comes along, so nobody has to install it. Windows Update doesn't reach that copy, so take the newest one this PC has.
$net = dotnet --list-runtimes | ForEach-Object { if ($_ -match '^Microsoft\.WindowsDesktop\.App (10\.0\.\d+) ') { [version]$Matches[1] } } | Sort-Object | Select-Object -Last 1
if (-not $net) { throw 'The .NET 10 desktop runtime is missing. Install the .NET 10 SDK.' }

# A folder of its own, emptied first: publishing never removes files that no longer belong.
$files = 'dist\installer-files'; if (Test-Path -LiteralPath $files) { Remove-Item -LiteralPath $files -Recurse -Force }
# The path is relative to the project, because the SDK's copy step fails on full paths with an apostrophe.
dotnet publish src/Tributary.App -c Release -r win-x64 --self-contained "-p:RuntimeFrameworkVersion=$net" -p:PublishDir=..\..\dist\installer-files\ -v quiet; if ($LASTEXITCODE) { throw 'Publishing failed.' }
$packs = "$env:USERPROFILE\.nuget\packages"; New-Item -ItemType Directory "$files\licenses" | Out-Null
Copy-Item -LiteralPath "$packs\microsoft.netcore.app.runtime.win-x64\$net\LICENSE.TXT" "$files\licenses\dotnet.txt"
Copy-Item -LiteralPath "$packs\microsoft.netcore.app.runtime.win-x64\$net\THIRD-PARTY-NOTICES.TXT" "$files\licenses\dotnet-third-party.txt"
Copy-Item -LiteralPath "$packs\microsoft.windowsdesktop.app.runtime.win-x64\$net\LICENSE" "$files\licenses\dotnet-desktop.txt"
Copy-Item LICENSE "$files\licenses\tributary.txt"; Copy-Item THIRD-PARTY-NOTICES.md "$files\licenses\third-party.txt"
$sdk = "$packs\microsoft.web.webview2\$(([xml](Get-Content src\Tributary.App\Tributary.App.csproj -Raw)).SelectSingleNode("//PackageReference[@Include='Microsoft.Web.WebView2']").Version)"
Copy-Item -LiteralPath "$sdk\LICENSE.txt" "$files\licenses\webview2.txt"; Copy-Item -LiteralPath "$sdk\NOTICE.txt" "$files\licenses\webview2-third-party.txt"
# Microsoft's full package for WebView2, for the few PCs without it, so the setup needs no internet. It stays in dist, and is only downloaded again (295 MB) when Microsoft has a newer one.
if (-not $WebSetup)
{
    $web = 'dist\MicrosoftEdgeWebView2RuntimeInstallerX64.exe'; curl.exe -fsSL -R -z $web -o $web 'https://go.microsoft.com/fwlink/p/?LinkId=2124701'
    if (-not (Test-Path -LiteralPath $web)) { throw 'WebView2 could not be downloaded.' }
    $sign = Get-AuthenticodeSignature -LiteralPath $web
    if ($sign.Status -ne 'Valid' -or $sign.SignerCertificate.Subject -notmatch 'O=Microsoft Corporation,') { Remove-Item -LiteralPath $web; throw 'The WebView2 package is incomplete or not signed by Microsoft, so it was removed. Run this again to download it.' }
}
$defines = @("/DSuffix=$Suffix", "/DSignal=$Signal", "/DArgs=$More"); if ($WebKey) { $defines += "/DWebKey=$WebKey" }; if ($WebSetup) { $defines += "/DWebSetup=$WebSetup" }
& $iscc /Q @defines installer\Tributary.iss; if ($LASTEXITCODE) { throw 'Building the installer failed.' }
Remove-Item -LiteralPath $files -Recurse -Force
Get-Item -LiteralPath ('dist\Tributary' + $Suffix.Replace(' ', '-') + '-Setup.exe') | ForEach-Object { '{0}  {1:n1} MB, with .NET {2}' -f $_.FullName, ($_.Length / 1MB), $net }
