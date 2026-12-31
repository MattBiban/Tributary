# Tributary: notes for working on this repo

Windows audio mixer. C# / .NET 10, WASAPI, WebView2 interface in plain JS (no build step, no npm).

## Commands
- Build: `dotnet build Tributary.slnx`
- Test: `dotnet test Tributary.slnx`
- Installer: `powershell -NoProfile -ExecutionPolicy Bypass -File tools/build-installer.ps1` (writes `dist/Tributary-Setup.exe`, needs Inno Setup 6 and internet). Check it with `tools/installer-check.ps1`, run the same way: a good minute, installs a second copy under another name, lets it update itself and removes it.
- Release: raise `<Version>` in `Directory.Build.props`, run all checks, build the installer, commit and push, then `gh release create vX.Y.Z dist/Tributary-Setup.exe`. Every installed Tributary offers it within a day, so the tag has to be `vX.Y.Z` and the file has to keep its name. Publish only when asked to.
- GitHub builds and tests every push (`.github/workflows/build.yml`). A tag `vX.Y.Z` also makes a draft release there, which nobody gets before it is published. `docs/PRIVACY.md` lists every connection the app and the setup make: keep it true.
- The Tributary in daily use is the installed one, in `%LOCALAPPDATA%\Programs\Tributary`. To update it, run the setup file. Never copy files into that folder.
- Publish without an installer: `dotnet publish src/Tributary.App -c Release` (writes `dist/Tributary`; don't pass `-o`, it breaks on paths with an apostrophe)
- UI in a browser: run `Tributary.exe --headless --port 47800 --token dev --data .devdata --ui src/Tributary.App/ui`, open `http://localhost:47800/?token=dev`. UI edits only need a reload.
- Real hardware: with that running, `node tools/live-check.mjs http://localhost:47800 dev "<output device name>"`. It plays a -50 dBFS tone and changes that data folder's mix.

- Tributary in Windows: with a dev instance running and the device installed, `node tools/virtual-check.mjs http://localhost:47800 dev` checks its speakers and microphones in about 15 seconds. It replaces that data folder's mix. Only one instance can hold the device, so close the real app first.
- Close a headless instance with `{"c":"quit"}`, never by killing it: that unplugs the device properly.

## Rules
- `Engine.ProcessBlock` and all of `Dsp/` run on the audio thread: no allocation, I/O, LINQ or waiting. A test enforces zero allocation.
- Every state change goes through `Controller.Execute` or `Controller.Set`, so UI, hotkeys, MIDI and API behave the same.
- New setting: add a field with `[Range]` in `State.cs`, use it in the engine, add a control in both views: `ui/panel.js` (Stream) and `ui/scene/panel.js` (Scene). Saving, clamping and sync follow automatically.
- Solo affects A mixes only. Never let it change what B mixes (calls, streams) hear.
- Keep `GuardFeedback` ahead of anything that opens a stream or changes a route.
- The server stays on localhost with token and Origin checks. Insert UI text through `h()`, never `innerHTML`.
- Always pass `--data .devdata` while developing, so the real settings stay untouched.
- Two views of one mixer: Stream in `ui/`, Scene in `ui/scene/`. What both need goes in `base.js`, `presets.js`, `curves.js` or `dialogs.js`, never copied. Check changes to those in both.
- Interface colours carry meaning: pink is what you hear, orange is what others hear, white ink is clipping or muted by hand, grey is silent. Black is the normal look, and `.light` swaps the tokens. See `DESIGN.md`.
- The virtual device runs on a kernel driver that isn't ours. Attach once, detach once, in silence, and only in low-latency mode. Never add reconnect loops.
- Wireless DualSense (`Pad/`): switch the controller's microphone on only while `PadLink.Safe` holds, or games read it as button presses. A test enforces it. In HidHide's lists touch only our own entries, and show the controller again before the virtual one is unplugged.
- `buses.N.exclusive` plays past driver effects such as DTS. Release every COM object of a stream when it closes, or the device stays locked.
- List devices with `Native.Endpoints()`, not NAudio's `FriendlyName`, which leaks.
- The voice network runs on `VoiceCleaner`'s own thread, never on the audio thread. Its weights come from `tools/voice-model/convert.py`; don't edit `voice.bin`.
- Original work only: no VB-Audio code, assets, drivers or licence workarounds.

See `docs/ARCHITECTURE.md` and `docs/ROADMAP.md`.
