# Builds dist/Tributary-Setup.exe:  powershell -ExecutionPolicy Bypass -File tools/build-installer.ps1
# Needs Inno Setup 6:               winget install JRSoftware.InnoSetup --scope user
# The parameters are only for tools/installer-check.ps1.
param([string]$Suffix = '', [string]$Signal = '', [string]$More = '', [string]$WebKey = '', [string]$NetRoot = '', [string]$Server = '')
$ErrorActionPreference = 'Stop'; Set-Location -LiteralPath (Split-Path $PSScriptRoot)
$iscc = "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe", "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe" | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
if (-not $iscc) { throw 'Inno Setup 6 is missing. Install it with: winget install JRSoftware.InnoSetup --scope user' }

# The setup is small: it downloads .NET from Microsoft on a PC that has none. This looks up the newest 10.0 and pins the exact files. They stay in dist for the next time.
$list = Invoke-RestMethod 'https://builds.dotnet.microsoft.com/dotnet/release-metadata/10.0/releases.json' -UserAgent 'Tributary'
$net = $list.'latest-runtime'; if ($net -notmatch '^10\.0\.\d+$') { throw "Microsoft lists .NET $net, which is no finished 10.0." }
$latest = $list.releases | Where-Object { $_.runtime.version -eq $net } | Select-Object -First 1; $defines = @("/DNetVersion=$net")
foreach ($part in @('Net', 'runtime', 'dotnet-runtime-win-x64.zip'), @('Desktop', 'windowsdesktop', 'windowsdesktop-runtime-win-x64.zip'))
{
    $file = $latest.($part[1]).files | Where-Object name -eq $part[2]; $path = ([uri]$file.url).AbsolutePath -replace '^/dotnet/', ''; $zip = 'dist\' + ($path -split '/')[-1]
    New-Item -ItemType Directory dist -Force | Out-Null; if (-not (Test-Path -LiteralPath $zip)) { curl.exe -fsSL -o $zip $file.url; if ($LASTEXITCODE) { throw "$zip could not be downloaded." } }
    if ((Get-FileHash -LiteralPath $zip -Algorithm SHA512).Hash -ne $file.hash) { Remove-Item -LiteralPath $zip; throw "$zip is not what Microsoft lists, so it was removed. Run this again to download it." }
    $defines += "/D$($part[0])Path=$path", "/D$($part[0])Size=$((Get-Item -LiteralPath $zip).Length)", "/D$($part[0])Hash=$((Get-FileHash -LiteralPath $zip).Hash.ToLower())"
}
# WebView2 has no fixed version: Microsoft always gives out the newest. Only its size is noted, for the list in the setup.
$size = 0; foreach ($line in curl.exe -fsSIL 'https://go.microsoft.com/fwlink/p/?LinkId=2124701') { if ($line -match '^Content-Length: (\d+)') { $size = [long]$Matches[1] } }
if ($size -lt 50MB) { throw 'Microsoft did not say how large WebView2 is.' }; $defines += "/DWebSize=$size"

# A folder of its own, emptied first: publishing never removes files that no longer belong.
$files = 'dist\installer-files'; if (Test-Path -LiteralPath $files) { Remove-Item -LiteralPath $files -Recurse -Force }
# The path is relative to the project, because the SDK's copy step fails on full paths with an apostrophe.
dotnet publish src/Tributary.App -c Release -r win-x64 --self-contained false -p:PublishDir=..\..\dist\installer-files\ -v quiet; if ($LASTEXITCODE) { throw 'Publishing failed.' }
$packs = "$env:USERPROFILE\.nuget\packages"; New-Item -ItemType Directory "$files\licenses" | Out-Null
Copy-Item LICENSE "$files\licenses\tributary.txt"; Copy-Item THIRD-PARTY-NOTICES.md "$files\licenses\third-party.txt"; Copy-Item src\Tributary.Core\Dsp\voice-LICENSE.txt "$files\licenses\voice-model.txt"
$sdk = "$packs\microsoft.web.webview2\$(([xml](Get-Content src\Tributary.App\Tributary.App.csproj -Raw)).SelectSingleNode("//PackageReference[@Include='Microsoft.Web.WebView2']").Version)"
Copy-Item -LiteralPath "$sdk\LICENSE.txt" "$files\licenses\webview2.txt"; Copy-Item -LiteralPath "$sdk\NOTICE.txt" "$files\licenses\webview2-third-party.txt"
$defines += "/DSuffix=$Suffix", "/DSignal=$Signal", "/DArgs=$More"; if ($WebKey) { $defines += "/DWebKey=$WebKey" }; if ($NetRoot) { $defines += "/DNetRoot=$NetRoot" }
if ($Server) { $defines += "/DNetUrl=$Server", "/DWebUrl=$Server/webview.exe" }
& $iscc /Q @defines installer\Tributary.iss; if ($LASTEXITCODE) { throw 'Building the installer failed.' }
Remove-Item -LiteralPath $files -Recurse -Force
Get-Item -LiteralPath ('dist\Tributary' + $Suffix.Replace(' ', '-') + '-Setup.exe') | ForEach-Object { '{0}  {1:n1} MB, downloads .NET {2} where it is missing' -f $_.FullName, ($_.Length / 1MB), $net }
