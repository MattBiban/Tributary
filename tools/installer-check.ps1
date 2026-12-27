# Checks the installer with a second copy, "Tributary Test", beside the real one. About a minute, makes no sound:
#   powershell -ExecutionPolicy Bypass -File tools/installer-check.ps1
$ErrorActionPreference = 'Stop'; $root = Split-Path $PSScriptRoot; Set-Location -LiteralPath $root
$data = Join-Path $root '.devdata\installer-check'; $app = "$env:LOCALAPPDATA\Programs\Tributary Test"; $exe = "$app\Tributary.exe"; $port = 47861
$run = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'; $entry = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\Tributary Test_is1'; $link = "$env:APPDATA\Microsoft\Windows\Start Menu\Programs\Tributary Test.lnk"
if (Test-Path -LiteralPath $data) { Remove-Item -LiteralPath $data -Recurse -Force }; New-Item -ItemType Directory $data | Out-Null
$sha = [Security.Cryptography.SHA256]::Create().ComputeHash([Text.Encoding]::UTF8.GetBytes($data.ToLowerInvariant())); $id = '-' + (-join ($sha[0..7] | ForEach-Object { $_.ToString('X2') }))
$script:bad = 0; function Confirm-That($name, $ok) { if ($ok) { "ok    $name" } else { "FAIL  $name"; $script:bad++ } }
# Start-Process -Wait would also wait for the Tributary that the installer opens again.
function Start-Quietly($file) { $p = Start-Process $file '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART' -PassThru; $null = $p.Handle; if ($p.WaitForExit(60000)) { $p.ExitCode } else { 'still running' } }
function Start-Setup { Start-Quietly 'dist\Tributary-Test-Setup.exe' }
function Get-Copy { @(Get-Process Tributary -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $exe }) }
function Test-Answer { $end = (Get-Date).AddSeconds(12); while ((Get-Date) -lt $end) { try { Invoke-RestMethod "http://localhost:$port/api/state" -Headers @{ 'X-Token' = 'dev' } | Out-Null; return $true } catch { Start-Sleep -Milliseconds 250 } }; $false }
function Send-Command($json) { Invoke-RestMethod "http://localhost:$port/api/cmd" -Method Post -Headers @{ 'X-Token' = 'dev' } -Body $json | Out-Null }
function Get-Zoom { (Invoke-RestMethod "http://localhost:$port/api/state" -Headers @{ 'X-Token' = 'dev' }).state.settings.zoom }
# Stands in for Microsoft's WebView2 package, so this PC keeps the one it has. Notes how it was called and whether Tributary was open, and can fail.
$web = 'HKCU:\Software\Tributary Test'; $calls = "$data\webview.txt"; New-Item $web -Force | Out-Null
Add-Type -OutputAssembly "$data\webview.exe" -OutputType ConsoleApplication -TypeDefinition @"
using System; using System.Diagnostics; using System.IO; using System.Linq; using Microsoft.Win32;
static class Program { static int Main(string[] a) { using (var k = Registry.CurrentUser.CreateSubKey(@"Software\Tributary Test")) {
  bool open = Process.GetProcessesByName("Tributary").Any(p => p.MainModule.FileName == @"$exe"); File.AppendAllText(@"$calls", string.Join(" ", a) + (open ? " while open" : "") + "\n");
  if (k.GetValue("fail") != null) return 1; k.SetValue("pv", "1.2.3.4"); return 0; } } }
"@
function Get-Calls { if (Test-Path -LiteralPath $calls) { @(Get-Content -LiteralPath $calls) -join ';' } else { '' } }
& tools\build-installer.ps1 -Suffix ' Test' -Signal $id -More " --port $port --token dev --data $data" -WebKey 'Software\Tributary Test' -WebSetup "$data\webview.exe"

try {
  Set-ItemProperty $run 'Tributary Test' '"C:\old place\Tributary.exe" --minimized'
  Set-ItemProperty $web fail 1
  Confirm-That 'installs, even if WebView2 cannot be added' ((Start-Setup) -eq 0 -and (Get-Calls) -eq '/silent /install')
  Confirm-That 'both views are there' ((Test-Path -LiteralPath "$app\ui\index.html") -and (Test-Path -LiteralPath "$app\ui\scene\index.html"))
  Confirm-That 'brings every licence' (@('tributary', 'third-party', 'dotnet', 'dotnet-third-party', 'dotnet-desktop', 'webview2', 'webview2-third-party' | Where-Object { -not (Test-Path -LiteralPath "$app\licenses\$_.txt") }).Count -eq 0)
  Confirm-That 'does not say where it was built' (-not (Get-ChildItem -LiteralPath $app -Filter 'Tributary*.dll' | Where-Object { [Text.Encoding]::UTF8.GetString([IO.File]::ReadAllBytes($_.FullName)).Contains($root) }))
  Confirm-That 'Start menu entry' (Test-Path -LiteralPath $link)
  Confirm-That 'listed in Windows, with its version' ((Get-ItemProperty $entry).DisplayVersion -match '^\d+\.\d+\.\d+$')
  Confirm-That 'starts with Windows from the new place' ((Get-ItemProperty $run).'Tributary Test' -eq "`"$exe`" --minimized")
  Confirm-That 'stays closed when it was closed' ((Get-Copy).Count -eq 0)

  Start-Process $exe "--headless --port $port --token dev --data $data"; Confirm-That 'the installed copy runs' (Test-Answer)
  Confirm-That 'brings its own .NET' (((Get-Copy)[0].Modules | Where-Object ModuleName -eq 'coreclr.dll').FileName -eq "$app\coreclr.dll")
  # Mixes and scenes belong to whoever made them. A new user starts with the built-in mix.
  $new = Invoke-RestMethod "http://localhost:$port/api/state" -Headers @{ 'X-Token' = 'dev' }; $extra = Get-ChildItem -LiteralPath $app -Recurse -File | Where-Object { $_.Name -match 'state|scene|token' -or $_.Extension -eq '.json' -and $_.Name -notmatch '^Tributary\.(deps|runtimeconfig)\.json$' }
  Confirm-That 'brings no scenes or settings of anyone' (@($new.scenes).Count -eq 0 -and @($extra).Count -eq 0 -and -not ($new.state.buses | Where-Object { $_.device -and $_.device -notlike 'mic:*' }))
  $before = (Get-Copy)[0].Id; Set-Content -LiteralPath "$app\ui\left-over.js", "$app\left-over.dll" 'x'
  Remove-ItemProperty $web fail
  # Changed just before the update, so it only survives if Tributary saves while it closes.
  Send-Command '{"c":"set","path":"settings.zoom","value":1.2}'
  Confirm-That 'updates while running' ((Start-Setup) -eq 0)
  Confirm-That 'adds the missing WebView2, before Tributary opens again' ((Get-Calls) -eq '/silent /install;/silent /install')
  Confirm-That 'files of the old version are gone' (-not (Test-Path -LiteralPath "$app\ui\left-over.js") -and -not (Test-Path -LiteralPath "$app\left-over.dll"))
  Confirm-That 'open again after the update' ((Test-Answer) -and (Get-Copy).Count -eq 1 -and (Get-Copy)[0].Id -ne $before)
  Confirm-That 'the update keeps the settings' ((Get-Zoom) -eq 1.2)
  Confirm-That 'closed the normal way, without a crash' (-not (Test-Path -LiteralPath "$data\crash.txt"))

  Confirm-That 'leaves a WebView2 that is there alone' ((Start-Setup) -eq 0 -and (Get-Calls) -eq '/silent /install;/silent /install')

  $gone = Start-Quietly "$app\unins000.exe"; for ($i = 0; $i -lt 40 -and (Test-Path -LiteralPath $app); $i++) { Start-Sleep -Milliseconds 250 }
  Confirm-That 'uninstalls while running' ($gone -eq 0 -and (Get-Copy).Count -eq 0 -and -not (Test-Path -LiteralPath $app))
  Confirm-That 'leaves nothing in the Start menu, the list of apps or the start of Windows' (-not (Test-Path -LiteralPath $link) -and -not (Test-Path $entry) -and $null -eq (Get-ItemProperty $run).'Tributary Test')
  Confirm-That 'uninstalling keeps the settings' ((Test-Path -LiteralPath "$data\state.json") -and (Get-Content -LiteralPath "$data\state.json" -Raw | ConvertFrom-Json).settings.zoom -eq 1.2)

  # Something that holds the name and never closes stands in for a Tributary that hangs.
  $stuck = New-Object Threading.EventWaitHandle($false, 'AutoReset', "Tributary-quit$id")
  Confirm-That 'changes nothing while Tributary will not close' ((Start-Setup) -ne 0 -and -not (Test-Path -LiteralPath $exe)); $stuck.Dispose()
}
finally {
  Get-Copy | ForEach-Object { try { Send-Command '{"c":"quit"}' } catch { } }
  Remove-ItemProperty $run 'Tributary Test' -ErrorAction SilentlyContinue; Remove-Item $web -ErrorAction SilentlyContinue; Remove-Item -LiteralPath $data, 'dist\Tributary-Test-Setup.exe' -Recurse -Force -ErrorAction SilentlyContinue
}
if ($script:bad) { "$script:bad failed"; exit 1 } else { 'All passed' }
