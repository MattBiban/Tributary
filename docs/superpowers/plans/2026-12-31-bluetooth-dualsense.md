# Wireless DualSense: plan

Design: `docs/superpowers/specs/2026-12-31-bluetooth-dualsense-design.md`. Every part starts with its tests. One commit per finished step, no push.

## Step 1: virtual controller, and hiding the real one

| Order | Part | Tests first |
|---|---|---|
| 1 | `Pad/PadFormat.cs`: pure functions over spans | A microphone frame is never read as buttons, whatever is in it. Buttons convert byte for byte. Broken, short and foreign reports are dropped. Game reports get the right header and checksum, lose microphone, volume and mute, and keep rumble, triggers and lights. Two waiting reports merge without losing a change |
| 2 | `Virtual/UsbPad.cs`, with what it shares with `UsbSound` in `Virtual/UsbDevice.cs` | Descriptors are well formed and add up to the 63 bytes of a report. Feature reports come from the copy, unknown ones are refused |
| 3 | `VirtualHub`: interrupt transfers, control requests with data, a port that isn't a sound card | Through the USB/IP client: a read waits until there is something new, can be cancelled, and gets the newest state. Microphone frames complete nothing. A game's report arrives whole. Sound keeps real time next to 600 reports a second |
| 4 | `Pad/HidHide.cs`: control device, lists, only our own entries | List format both ways. Hiding keeps what others entered, showing takes out only ours, stale entries of ours go |
| 5 | `Pad/PadLink.cs`: the real controller on its own thread | Silence for half a second centres the sticks and releases everything |
| 6 | `Controller`, `VirtualDriver`: order of plugging, hiding, closing | The virtual controller is wanted only after a real one was seen, and never counts as a sound device |
| 7 | Measure with the real controller, then the user plays a real game | Delay between real and virtual report, at most 5 ms |

Decisions the design leaves open:

- **On connecting:** hide, open, read the feature reports, then plug in the virtual controller. Tributary tries to open the real one alone. When that fails, another program still holds it, usually Windows itself. Switching the controller off and on doesn't change that. Ending the connection from the PC does, so Settings then shows **Reconnect**.
- **Feature reports** 5, 9, 20 and 22 (hex) are read once and answered from that copy. Everything else is refused, and nothing a program writes there reaches the real controller. So no tool can start a firmware update through the virtual one.
- **Newest wins.** A press is handed on at once. Nothing is queued, so nothing gets old.
- **A game's reports merge** while one is still being sent, because each carries only what changes.
- **The lamp** needs one report after connecting, or it ignores colours over Bluetooth.
- It needs Tributary's own devices, because the driver behind them carries the virtual controller.

**Stop here** for the user's test.

## Step 2: microphone

`Pad/PadMic.cs` with Windows' own Opus decoder on its own thread and the existing FIFO and drift reader. `SourceKind.DualSense` in `Devices.cs`: Windows device with the cable in, Bluetooth otherwise. Tests: missing frames become silence, no allocation while reading, the switch in both directions. The controller sends only while an input uses it.

## Step 3: settings and docs

One switch in `ui/panel.js` and `ui/scene/panel.js` with the controls that exist, the new input in the shared source list, the uninstall step in `installer/Tributary.iss`, then README, PRIVACY (HidHide download, and its own update check), ARCHITECTURE, ROADMAP and third-party notices.

## Step 4: all checks

Both views in the browser, `virtual-check`, `live-check`, `installer-check`, then a setup file to try.
