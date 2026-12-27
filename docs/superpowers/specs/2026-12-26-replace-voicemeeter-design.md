# Replacing Voicemeeter: design

Approved by the user on 2026-12-26: build and install the cables now, black desk with pink signal, every feature the user would use.

## 1. Virtual cables and mics

**Goal:** Cables A-D (a playback device wired to its own recording device) and Mics B1-B3 (recording devices that carry a mix), installed and removed from Settings with one click each.

**Constraint:** Windows only loads kernel drivers signed by Microsoft. Test-signing mode needs Secure Boot off, which anti-cheat games refuse.

**Approach:** Tributary emulates seven USB Audio Class 1 sound cards in user mode and exports them over the USB/IP protocol on localhost. The open-source [usbip-win2](https://github.com/vadimgrn/usbip-win2) driver (BSD-2-Clause, signed through Microsoft) plugs them into Windows, whose own `usbaudio.sys` creates the audio devices.

| Unit | Does | File |
|---|---|---|
| `UsbAudioDevice` | Descriptors and control requests for one cable or mic | `Cables/UsbAudio.cs` |
| `CableHub` | USB/IP server, isochronous timing, audio FIFOs | `Cables/CableHub.cs` |
| `CableDriver` | Detects, installs, attaches, detaches and removes usbip-win2 | `Cables/CableDriver.cs` |

- Everything is 48 kHz, 24-bit, stereo, full speed: 288 bytes per millisecond each way.
- Cables also feed a mixer input directly (`SourceKind.Cable`), and mixes feed mics directly (`cable:B1` as a bus device). Both skip a round trip through Windows.
- `GuardFeedback` treats a cable's playback side, recording side and direct tap as one node, so loops through a cable are blocked too.
- A virtual mic never becomes the clock master.

**Known driver problems in 0.9.8.1 and how we handle them**
- [#209](https://github.com/vadimgrn/usbip-win2/issues/209), blue screen in the default receive path. Fixed upstream, not released. We always attach with `--receive-mode low-latency`, which does not use that path. Not proven to be a complete fix.
- [#200](https://github.com/vadimgrn/usbip-win2/issues/200), silent recordings. We stamp `start_frame` with the interrupt time the driver compares against.

**Install:** download the pinned release, check its pinned SHA-256, run it elevated and silent, attach the devices, then put the Windows default devices back if they moved.

**Limit:** the devices exist only while Tributary runs.

## 2. Mixer features

| Feature | Where |
|---|---|
| Per-app volume, mute and output device | `Audio/AppAudio.cs`, Apps tab |
| Start with Windows | `settings.startWithWindows`, App project |
| Volume keys control a mix | `settings.volumeKeys`, `volumeBus`, keyboard hook in `Bindings.cs` |
| Per-mix fader view | Interface only: faders edit `sendGain` for the chosen mix |
| Listen to any mix on A1 | `settings.listen`, engine; resets on start |
| Input limiter | `strips.N.limit`, after warmth, before the fader |
| More shortcut actions | step, listen, player, any on/off setting |
| Export and import settings | `export`, `import` commands with a file dialog |
| Audio file player | `SourceKind.Player`, streams from disk |

Left out: ASIO, surround, VBAN, karaoke, 3D panel.

## 3. Interface

Same layout: inputs left, mixes right, detail below. Black everywhere; pink means live. Mute turns a strip grey, clipping turns white. Fixes: cut-off output names, a detail panel that ran off the right edge, and a flat unsorted device list.

## 4. Removing Voicemeeter

Only after a tone passes through every cable and mic on this PC, measured with `tools/cable-check.mjs`.

## 5. Tests

- A USB/IP client in the tests imports a device, reads its descriptors, and streams isochronous audio both ways.
- Existing rules hold: no allocation on the audio thread, solo never changes B mixes, feedback guard first.
