# Architecture

```
mic / device / app / everything else -> CaptureStream, RestStream -> StereoFifo -> DriftReader -> strip DSP -> sends -> bus DSP -> RenderStream -> device
                                                                        \-> reverb, echo -/      \-> Recorder
```

| Part | File |
|---|---|
| State, ranges, path get/set | `src/Tributary.Core/State.cs` |
| Mix graph | `src/Tributary.Core/Engine.cs` |
| Commands, scenes, saving, telemetry | `src/Tributary.Core/Controller.cs` |
| Hotkeys, MIDI | `src/Tributary.Core/Bindings.cs` |
| HTTP and WebSocket | `src/Tributary.Core/Server.cs` |
| WASAPI streams, device matching | `src/Tributary.Core/Audio/` |
| Filters, dynamics, effects, resampling | `src/Tributary.Core/Dsp/` |
| App volume, app routing, Windows defaults | `src/Tributary.Core/Audio/WindowsAudio.cs` |
| Tributary in Windows: USB audio device, USB/IP server, driver install | `src/Tributary.Core/Virtual/` |
| Window, tray, file pickers, start with Windows | `src/Tributary.App/Program.cs` |
| One copy at a time, and signals to it | `src/Tributary.App/Instance.cs` |
| Installer | `installer/Tributary.iss`, `tools/build-installer.ps1` |
| Interface | `src/Tributary.App/ui/` |

- **Clock.** The first running output is the master; its thread pulls 120-sample blocks (2.5 ms). A fallback thread keeps time when nothing is playing.
- **Drift.** Every other device has its own clock. `DriftReader` watches its buffer level and resamples by up to 0.4% to hold it steady. Shortening the delay is limited to 0.1%, so the pitch never audibly bends. For devices and apps it also looks for the shortest buffer that holds: it keeps 2 ms of reserve, plus one whole packet while packets arrive so close to a read that they could fall on either side of it. A gap raises the reserve, and calm minutes lower it again.
- **Delay.** An output queues one driver period plus 1 ms, not the whole buffer Windows offers. On drivers with 10 ms periods, `RenderStream` works 3 ms after Windows asks, because microphone packets arrive at that same moment and would otherwise wait a full turn. `settings.extraBuffer` turns all of this off.
- **Direct output.** `buses.N.exclusive` opens the device in WASAPI exclusive mode (`Client.Direct`): two buffers of 5 ms, 24 bits where the device takes them. It is the only dependable way past driver effects: switching off "audio enhancements" left DTS running on a Realtek output. When Windows refuses, `RenderStream` plays the shared way, and the status gives the reason in `refused`. "In use" is normal right after a start, while apps still leave the device, so `Devices.Reconcile` asks again after 1.5 s and then ever more rarely, eight times at most. A device without a hardware volume gets Windows' volume applied in software, or it would play at full level. Both COM objects of a stream must be released, or our own closed stream keeps the device locked.
- **Scenes and direct output.** Loading a scene, Default included, keeps `exclusive` and `rate` as they are for every mix that stays on the same device. They belong to the device, and older scenes don't have them.
- **Sample rate.** The engine, the inputs and the recordings are always 48 kHz. `buses.N.rate` is what a direct output runs at. `Client.Rates` asks the device what it takes before it is opened (2 ms), and a rate it doesn't take becomes 48 kHz or the next best. `RateConverter` turns 48 kHz into it by an exact fraction, on the output's own thread; at 48 kHz it isn't there at all. An output that isn't direct follows Windows, and `rate` in the status shows the result.
- **State.** The audio thread reads plain fields that the control side writes. Adding or removing inputs swaps the strip array.
- **Tributary in Windows.** Windows only loads signed drivers, so Tributary brings no driver of its own. The signed usbip-win2 driver adds a virtual USB port; `VirtualHub` answers on it over localhost as one USB Audio Class 1 device (48 kHz, 24-bit, stereo), and Windows' own USB audio driver turns it into Speakers (Tributary) and Microphone (Tributary). B mixes feed the microphones directly, without a second pass through WASAPI.
- **What apps play there.** The speakers' USB data is thrown away. Apps are captured per process, which works on any device and keeps them apart. That tap sits before the device's Windows volume, so the engine applies the volume and mute of Speakers (Tributary) itself.
- **Everything else.** Without App inputs it is one loopback of Speakers (Tributary). With them, `RestStream` adds up one capture per app that has no input. A capture includes the processes an app started, so an app that started a claimed one is left out, or its sound would arrive twice.
- **Apps heard directly.** `DirectMask` holds an app's A sends to the device where the app already plays, and B sends never. The last known place is kept while the app is paused, so nothing flips when it starts again.
- **Driver care.** The device is attached once per run and detached once, while nothing plays or records. Attach uses `--receive-mode low-latency` because of usbip-win2 issue 209. Packets are stamped with precise interrupt time, or Windows records nothing. "Audio enhancements" are switched off, because Windows adds gain control and noise removal to any microphone.
- **Windows defaults.** Windows makes every new device the default. `VirtualDriver.Settle` puts the previous one back, unless the user chose Tributary (`settings.playHere`, `settings.recordHere`).
- **Device names.** Read them with `Native.Endpoints()`. NAudio's `FriendlyName` leaks and costs a quarter of a core when polled.
- **Saving.** `state.json` is flushed and swapped in, with the previous version in `state.json.bak`. An unreadable file falls back to that one.
- **Two views.** `settings.view` is `scene` or `stream`. The server answers `/` with that view's page, and a page that hears of another view loads itself again. Both talk to the same engine through the same settings, so there is nothing to convert.
- **Layout of Scene view.** `lane` (width, 0 is standard) and `folded` belong to each input and mix; `settings.layout` holds the order of the mixes, the height above the faders and the height of the details. Scenes store all of it. The order of mixes is only for display, in both views: indexes never change. `settings.zoom` is the size of the page, applied by the window.
- **Listening.** `settings.listen` swaps what A1 plays, with a crossfade. A1 is processed last so it can borrow any finished mix.
- **Interface files.** Plain scripts that share one global scope, in the order of the page that loads them. `watch(path, fn)` keeps a control in step with one setting; `scope()` drops watchers when their part of the page is rebuilt.
  - Shared, in `ui/`: `base.js` (connection, state, controls, view switch, size), `presets.js`, `curves.js` (EQ and compressor graphs), `dialogs.js` (sources, devices, setup, scenes).
  - Stream view, in `ui/`: `index.html`, `style.css`, `core.js`, `mixer.js` (sounds and listeners), `streams.js` (the canvas between them), `graphs.js` (levels, delay), `panel.js` (card and pages), `app.js`.
  - Scene view, in `ui/scene/`: the same names, where `mixer.js` is the desk and `panel.js` the details below it.
- **One copy at a time.** A second start asks the running copy to show its window through the Windows event `Tributary-show`, and ends. A start with `--minimized` just ends. Copies with `--data` have names of their own, so they run beside the real one.
- **Installer.** It asks Tributary to close through the event `Tributary-quit`. That name exists until the virtual device is unplugged, so the installer waits for it to go, and changes nothing if it doesn't. It never ends the process.
- **WebView2.** Microsoft's full x64 package travels along, so the setup needs no internet. That is 295 of its 332 MB. The build checks Microsoft's signature, keeps the package in `dist` and downloads it again only when there is a newer one. It is unpacked and run only where WebView2 is missing, adds it for this user, and WebView2 updates itself from then on. Uninstalling Tributary leaves WebView2, because other apps may use it.
- **.NET.** The installer brings the runtime, in the program's own folder: no second setup and no administrator prompt. `build-installer.ps1` takes the newest version on the PC that builds, because security fixes only reach that copy through a new setup file. A plain `dotnet publish` and debug builds use the runtime of the PC.
- **Start with Windows.** The entry holds the full path. The installer moves an existing one to the installed copy. Tributary only repairs an entry that is missing or leads nowhere, so a development build never takes it over.
- **Files.** `%APPDATA%\Tributary`: `state.json`, `state.json.bak`, `scenes/`, `presets/` (voice presets of this user only: a file per preset, with setting names of an input and their values, read at the start), `api-token.txt`, `driver/`, and `cable-driver-installed-by-tributary.txt`, which marks the driver as ours to remove.
