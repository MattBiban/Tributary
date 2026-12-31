# Checks the installer with a second copy, "Tributary Test", beside the real one. A good minute, makes no sound:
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
function Get-Runtime { ((Get-Copy)[0].Modules | Where-Object ModuleName -eq 'coreclr.dll').FileName }
function Get-Update { (Invoke-RestMethod "http://localhost:$port/api/cmd" -Method Post -Headers @{ 'X-Token' = 'dev' } -Body '{"c":"status"}').update }
function Wait-Update($phase) { for ($i = 0; $i -lt 40; $i++) { $u = Get-Update; if ($u.phase -eq $phase) { return $u }; Start-Sleep -Milliseconds 250 }; $u }
function Get-Zoom { (Invoke-RestMethod "http://localhost:$port/api/state" -Headers @{ 'X-Token' = 'dev' }).state.settings.zoom }
# Stands in for Microsoft's server and for GitHub, with the real files, but from this PC. It notes what was asked for, and can be off, like a PC without internet.
$net = "$data\shared-net"; Add-Type -TypeDefinition @"
using System; using System.Collections.Generic; using System.IO; using System.Net; using System.Threading;
public static class StandIn {
  public static volatile bool Off; public static readonly List<string> Asked = new List<string>(); static HttpListener web;
  public static void Start(string prefix, string dist, string data) { web = new HttpListener(); web.Prefixes.Add(prefix); web.Start(); new Thread(() => { try { while (true) { var c = web.GetContext(); ThreadPool.QueueUserWorkItem(_ => Answer(c, dist, data)); } } catch { } }) { IsBackground = true }.Start(); }
  static void Answer(HttpListenerContext c, string dist, string data) { try {
    string name = Path.GetFileName(c.Request.Url.AbsolutePath), file = name == "Tributary-Setup.exe" ? Path.Combine(dist, "Tributary-Test-Setup.exe") : Path.Combine(name == "webview.exe" || name == "latest" ? data : dist, name); if (Off || !File.Exists(file)) { c.Response.StatusCode = 503; c.Response.Close(); return; }
    if (name != "latest") lock (Asked) Asked.Add(name.Split('-')[0]); using (var s = File.OpenRead(file)) { c.Response.ContentLength64 = s.Length; s.CopyTo(c.Response.OutputStream); } c.Response.Close(); } catch { } }
  public static string Take() { lock (Asked) { var x = string.Join(";", Asked); Asked.Clear(); return x; } }
  public static void Stop() { if (web != null) web.Close(); }
}
"@
# Stands in for Microsoft's WebView2 package, so this PC keeps the one it has. Notes how it was called and whether Tributary was open, and can fail.
$web = 'HKCU:\Software\Tributary Test'; $calls = "$data\webview.txt"; New-Item $web -Force | Out-Null
Add-Type -OutputAssembly "$data\webview.exe" -OutputType ConsoleApplication -TypeDefinition @"
using System; using System.Diagnostics; using System.IO; using System.Linq; using Microsoft.Win32;
static class Program { static int Main(string[] a) { using (var k = Registry.CurrentUser.CreateSubKey(@"Software\Tributary Test")) {
  bool open = Process.GetProcessesByName("Tributary").Any(p => p.MainModule.FileName == @"$exe"); File.AppendAllText(@"$calls", string.Join(" ", a) + (open ? " while open" : "") + "\n");
  if (k.GetValue("fail") != null) return 1; k.SetValue("pv", "1.2.3.4"); return 0; } } }
"@
function Get-Calls { if (Test-Path -LiteralPath $calls) { @(Get-Content -LiteralPath $calls) -join ';' } else { '' } }
& tools\build-installer.ps1 -Suffix ' Test' -Signal $id -More " --port $port --token dev --data $data --updates http://localhost:47862/latest" -WebKey 'Software\Tributary Test' -NetRoot $net -Server 'http://localhost:47862'
[StandIn]::Start('http://localhost:47862/', "$root\dist", $data); $all = 'dotnet;windowsdesktop'; $core = 'dotnet\shared\Microsoft.NETCore.App'; $desk = 'dotnet\shared\Microsoft.WindowsDesktop.App'

try {
  Set-ItemProperty $run 'Tributary Test' '"C:\old place\Tributary.exe" --minimized'
  [StandIn]::Off = $true; Confirm-That 'changes nothing without internet, when .NET is missing' ((Start-Setup) -eq 7 -and -not (Test-Path -LiteralPath $exe) -and -not (Test-Path $entry))
  [StandIn]::Off = $false; Set-ItemProperty $web fail 1
  Confirm-That 'installs, even if WebView2 cannot be added' ((Start-Setup) -eq 0 -and (Get-Calls) -eq '/silent /install')
  $own = (Get-ChildItem -LiteralPath "$app\$core").Name; Confirm-That 'downloads .NET and WebView2, each once' ([StandIn]::Take() -eq "$all;webview.exe" -and $own -match '^10\.0\.\d+$' -and -not (Test-Path -LiteralPath "$app\dotnet-new"))
  Confirm-That 'both views are there' ((Test-Path -LiteralPath "$app\ui\index.html") -and (Test-Path -LiteralPath "$app\ui\scene\index.html"))
  Confirm-That 'brings every licence' (@('tributary', 'third-party', 'voice-model', 'webview2', 'webview2-third-party' | Where-Object { -not (Test-Path -LiteralPath "$app\licenses\$_.txt") }).Count -eq 0)
  Confirm-That 'does not say where it was built' (-not (Get-ChildItem -LiteralPath $app -Filter 'Tributary*.dll' | Where-Object { [Text.Encoding]::UTF8.GetString([IO.File]::ReadAllBytes($_.FullName)).Contains($root) }))
  Confirm-That 'Start menu entry' (Test-Path -LiteralPath $link)
  Confirm-That 'listed in Windows, with its version' ((Get-ItemProperty $entry).DisplayVersion -match '^\d+\.\d+\.\d+$')
  Confirm-That 'starts with Windows from the new place' ((Get-ItemProperty $run).'Tributary Test' -eq "`"$exe`" --minimized")
  Confirm-That 'stays closed when it was closed' ((Get-Copy).Count -eq 0)

  Start-Process $exe "--headless --port $port --token dev --data $data --updates http://localhost:47862/latest"; Confirm-That 'the installed copy runs' (Test-Answer)
  Confirm-That 'on the .NET that came with it' ((Get-Runtime) -eq "$app\$core\$own\coreclr.dll")
  # Mixes and scenes belong to whoever made them. A new user starts with the built-in mix.
  $new = Invoke-RestMethod "http://localhost:$port/api/state" -Headers @{ 'X-Token' = 'dev' }; $extra = Get-ChildItem -LiteralPath $app -Recurse -File | Where-Object { $_.Name -match 'state|scene|token' -or $_.Extension -eq '.json' -and $_.Name -notmatch '\.(deps|runtimeconfig)\.json$' }
  Confirm-That 'brings no scenes or settings of anyone' (@($new.scenes).Count -eq 0 -and @($extra).Count -eq 0 -and -not ($new.state.buses | Where-Object { $_.device -and $_.device -notlike 'mic:*' }))
  $before = (Get-Copy)[0].Id; Set-Content -LiteralPath "$app\ui\left-over.js", "$app\left-over.dll" 'x'
  Remove-ItemProperty $web fail
  # Changed just before the update, so it only survives if Tributary saves while it closes.
  Send-Command '{"c":"set","path":"settings.zoom","value":1.2}'
  Confirm-That 'updates while running' ((Start-Setup) -eq 0)
  Confirm-That 'downloads only what is missing: WebView2, while Tributary still plays' ([StandIn]::Take() -eq 'webview.exe' -and (Get-Calls) -eq '/silent /install;/silent /install while open')
  Confirm-That 'files of the old version are gone' (-not (Test-Path -LiteralPath "$app\ui\left-over.js") -and -not (Test-Path -LiteralPath "$app\left-over.dll"))
  Confirm-That 'open again after the update' ((Test-Answer) -and (Get-Copy).Count -eq 1 -and (Get-Copy)[0].Id -ne $before)
  Confirm-That 'the update keeps the settings' ((Get-Zoom) -eq 1.2)
  Confirm-That 'closed the normal way, without a crash' (-not (Test-Path -LiteralPath "$data\crash.txt"))

  Confirm-That 'leaves a WebView2 that is there alone' ((Start-Setup) -eq 0 -and [StandIn]::Take() -eq '')

  # The same files under an older number stand in for an older .NET.
  Send-Command '{"c":"quit"}'; for ($i = 0; $i -lt 40 -and (Get-Copy).Count; $i++) { Start-Sleep -Milliseconds 250 }; Rename-Item -LiteralPath "$app\$core\$own" '10.0.1'; Rename-Item -LiteralPath "$app\$desk\$own" '10.0.1'
  $names = "$app\$desk\10.0.1\Microsoft.WindowsDesktop.App.runtimeconfig.json"; Set-Content -LiteralPath $names (Get-Content -LiteralPath $names -Raw).Replace($own, '10.0.1')
  Start-Process $exe "--headless --port $port --token dev --data $data --updates http://localhost:47862/latest"; $null = Test-Answer; $was = Get-Runtime
  [StandIn]::Off = $true; Confirm-That 'an older .NET will do without internet' ($was -eq "$app\$core\10.0.1\coreclr.dll" -and (Start-Setup) -eq 0 -and (Test-Answer) -and (Get-Runtime) -eq $was)
  [StandIn]::Off = $false; Confirm-That 'and is replaced while Tributary runs on it' ((Start-Setup) -eq 0 -and [StandIn]::Take() -eq $all -and (Test-Answer) -and (Get-Runtime) -eq "$app\$core\$own\coreclr.dll" -and -not (Test-Path -LiteralPath "$app\$core\10.0.1"))

  # Tributary finds a newer version by itself, and one command makes it replace itself. The setup it gets is the same one, so only the number is made up.
  $setup = Get-Item 'dist\Tributary-Test-Setup.exe'; $sum = (Get-FileHash -LiteralPath $setup.FullName).Hash.ToLower(); function Set-Release($sum) { Set-Content -LiteralPath "$data\latest" ('{"tag_name":"v99.0.0","assets":[{"name":"Tributary-Setup.exe","size":' + $setup.Length + ',"browser_download_url":"http://localhost:47862/Tributary-Setup.exe","digest":"sha256:' + $sum + '"}]}') }
  Set-Release ('0' * 64); Send-Command '{"c":"updateCheck"}'; $u = Wait-Update found; Confirm-That 'finds a newer version' ($u.version -eq '99.0.0' -and $u.ready -and $u.current -match '^\d+\.\d+\.\d+$')
  $before = (Get-Copy)[0].Id; Send-Command '{"c":"updateInstall"}'; Start-Sleep -Milliseconds 1500; $u = Get-Update; Confirm-That 'throws away a download with the wrong checksum' ($u.phase -eq 'found' -and $u.message -match 'damaged' -and (Get-Copy)[0].Id -eq $before)
  Set-Release $sum; Send-Command '{"c":"updateCheck"}'; $null = Wait-Update found; Send-Command '{"c":"updateInstall"}'; for ($i = 0; $i -lt 80 -and ((Get-Copy).Count -ne 1 -or (Get-Copy)[0].Id -eq $before); $i++) { Start-Sleep -Milliseconds 250 }
  Confirm-That 'updates itself, and its window comes back' ((Test-Answer) -and (Get-Copy)[0].Id -ne $before -and (Get-CimInstance Win32_Process -Filter "ProcessId=$((Get-Copy)[0].Id)").CommandLine -notmatch 'minimized' -and (Get-Zoom) -eq 1.2 -and [StandIn]::Take() -eq 'Tributary;Tributary')

  $gone = Start-Quietly "$app\unins000.exe"; for ($i = 0; $i -lt 40 -and (Test-Path -LiteralPath $app); $i++) { Start-Sleep -Milliseconds 250 }
  Confirm-That 'uninstalls while running' ($gone -eq 0 -and (Get-Copy).Count -eq 0 -and -not (Test-Path -LiteralPath $app))
  Confirm-That 'leaves nothing in the Start menu, the list of apps or the start of Windows' (-not (Test-Path -LiteralPath $link) -and -not (Test-Path $entry) -and $null -eq (Get-ItemProperty $run).'Tributary Test')
  Confirm-That 'uninstalling keeps the settings' ((Test-Path -LiteralPath "$data\state.json") -and (Get-Content -LiteralPath "$data\state.json" -Raw | ConvertFrom-Json).settings.zoom -eq 1.2)

  # A .NET that all apps share is used instead. This PC has a real one; the setup only sees empty folders.
  foreach ($part in 'Microsoft.NETCore.App', 'Microsoft.WindowsDesktop.App') { New-Item -ItemType Directory "$net\shared\$part\10.0.5" -Force | Out-Null; Set-Content -LiteralPath "$net\shared\$part\10.0.5\$part.deps.json" '{}' }
  $null = Start-Setup; Start-Process $exe "--headless --port $port --token dev --data $data --updates http://localhost:47862/latest"
  Confirm-That 'uses the .NET this PC has' ((Test-Answer) -and [StandIn]::Take() -eq '' -and -not (Test-Path -LiteralPath "$app\dotnet") -and (Get-Runtime) -like "$env:ProgramFiles\dotnet\shared\*")
  # What a crash leaves behind while a wireless controller is hidden. The controller here is made up.
  Send-Command '{"c":"quit"}'; for ($i = 0; $i -lt 40 -and (Get-Copy).Count; $i++) { Start-Sleep -Milliseconds 250 }; $left = "$data\controller-hidden.txt"; Set-Content -LiteralPath $left 'device HID\TRIBUTARY_TEST\1'
  $null = Start-Quietly "$app\unins000.exe"; for ($i = 0; $i -lt 40 -and (Test-Path -LiteralPath $app); $i++) { Start-Sleep -Milliseconds 250 }
  if (Get-Service HidHide -ErrorAction SilentlyContinue) { Confirm-That 'uninstalling shows a controller that a crash left hidden' (-not (Test-Path -LiteralPath $app) -and -not (Test-Path -LiteralPath $left)) } else { 'skip  a controller left hidden: HidHide is not on this PC' }

  # Something that holds the name and never closes stands in for a Tributary that hangs.
  $stuck = New-Object Threading.EventWaitHandle($false, 'AutoReset', "Tributary-quit$id")
  Confirm-That 'changes nothing while Tributary will not close' ((Start-Setup) -ne 0 -and -not (Test-Path -LiteralPath $exe)); $stuck.Dispose()
}
finally {
  [StandIn]::Stop()
  Get-Copy | ForEach-Object { try { Send-Command '{"c":"quit"}' } catch { } }
  Remove-ItemProperty $run 'Tributary Test' -ErrorAction SilentlyContinue; Remove-Item $web -ErrorAction SilentlyContinue; Remove-Item -LiteralPath $data, 'dist\Tributary-Test-Setup.exe' -Recurse -Force -ErrorAction SilentlyContinue
}
if ($script:bad) { "$script:bad failed"; exit 1 } else { 'All passed' }
