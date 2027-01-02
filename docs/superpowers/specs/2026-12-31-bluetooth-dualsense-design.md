# Wireless DualSense: design

Status: built on 2026-12-31, released in 1.3.0. Not tried by hand yet: sleep and a long session. Changed on 2027-01-02, after trying the cable: with both connected, the microphone stays on Bluetooth, because the controller then sends no sound over the cable.

**Goal:** The microphone of a DualSense works over Bluetooth as an input in Tributary, also while a game is played with that controller.

## 1. What was measured on 2026-12-31

| Question | Result |
|---|---|
| Does the controller send its microphone to Windows over Bluetooth? | Yes, after one HID report. Two runs of 6 s: 598 and 597 frames, all decoded, no checksum errors |
| Format | Opus, 71 bytes per 10 ms, 48 kHz, sound up to about 12 kHz |
| Decoder | Windows' own (`MSOpusDecoder.dll`) matches FFmpeg on synthetic frames when opened as stereo, in 0.04 ms per frame. No new library |
| Do buttons keep coming? | Yes, about 600 reports a second with the microphone on |
| Can other programs tell microphone data from buttons? | SDL can't: same report number, valid checksum, and it doesn't look at the flag. Read in its source, not tried in a game |
| Can Tributary open the controller for itself alone? | No. Windows refused with error 32, because another program had it open |

The last two rows decide the design: games must not see the real controller while its microphone is on.

### Protocol

Tried on the real controller, with `.devdata/pad-probe/btmic.py` (not in git):

- Reading feature report 5 switches the controller to its full reports. Without that they are short ones.
- **Microphone on:** output report `0x32`, 142 bytes: `32, seq << 4, 91, 01, 03`, zeros, then CRC32 at byte 138, little endian, over `A2` and the first 138 bytes. **Off:** the same with `02` as the fifth byte. `WriteFile` gets it padded with zeros to the longest output report, 547 bytes.
- **Input report** `0x31`, 78 bytes, CRC32 at byte 74 over `A1` and the first 74 bytes. Bit 1 of byte 1 set means microphone: the Opus frame is bytes 3 to 73 and starts with `D4` (stereo, 10 ms).
- **Decoder:** CLSID `63E17C10-2D43-4C42-8FE3-8D8B63E46A6A`, input type Opus with 2 channels, output type taken from `GetOutputAvailableType`, buffer size from `GetOutputStreamInfo`. See `mft.py` and `mftsyn.py` there.

Read in [DS5Dongle](https://github.com/awalol/DS5Dongle) and vDS, not tried yet:

- Without the microphone bit, bytes 2 to 64 of the input report are the 63 bytes that follow the number `01` in the USB report.
- A game's USB output report `02` (47 bytes of state) goes out as Bluetooth report `0x31`, 78 bytes: `31, seq << 4, 10`, the state, CRC32 at byte 74.

## 2. Approach

```
DualSense --Bluetooth--> Tributary --> buttons --> virtual wired DualSense --> games
          (hidden from       |
           other programs)   +-------> microphone --> input --> Enhance voice --> Microphone (Tributary)
games --> rumble, triggers, lights --> Tributary --> DualSense
```

- The **virtual controller** plugs in through the usbip-win2 driver that Tributary already uses. It has buttons, sticks, touchpad and motion, but no sound card. The microphone goes straight to an input.
- **[HidHide](https://github.com/nefarius/HidHide)** (MIT) hides the real controller from every program but Tributary. This is a second kernel driver.

**Not chosen**

| Alternative | Why not |
|---|---|
| Microphone only, nothing hidden | Random presses in games that use SDL |
| Opening the controller exclusively | Fails as soon as another program was first, as measured |
| Shipping [vDS](https://github.com/hurryman2212/vds) | A second service with its own copy of the USB/IP side, still a release candidate. Its protocol notes (MIT) are a reference |

## 3. Parts

| Unit | Does | File |
|---|---|---|
| `PadFormat` | Bluetooth report to USB report and back, checksums, telling microphone from buttons. Pure functions | `Pad/PadFormat.cs` |
| `PadLink` | Finds, opens, reads and writes the real controller on its own thread, and waits for it to come back | `Pad/PadLink.cs` |
| `PadMic` | Decodes and buffers the microphone, as an `IAudioSource` | `Pad/PadMic.cs` |
| `HidHide` | Detects and installs the driver, hides and shows the controller | `Pad/HidHide.cs` |
| `UsbPad` | Descriptors, control requests and state of the virtual controller | `Virtual/UsbPad.cs` |
| `VirtualHub` | Learns interrupt transfers, and a device that isn't a sound card | existing |

## 4. Behaviour

- **Off by default.** One switch in Settings, **Wireless DualSense**, installs HidHide: pinned release 1.5.230, checked by SHA-256 (GitHub lists none for it, so it is taken once from a copy whose signature was checked), one Windows prompt, then a restart.
- **Plugging in.** The virtual controller is plugged in when the real one first connects, and stays until Tributary closes. While the real one is away it rests: sticks centred, nothing pressed. This keeps the driver rule "attach once, detach once".
- **One microphone, two ways.** The new input is **DualSense microphone**. While Bluetooth is connected it uses that, otherwise the Windows device of the cable.
- **Battery.** The controller only sends its microphone while an input uses it.
- **Games can't switch the microphone off.** Rumble, triggers and lights pass through. The microphone, volume and mute fields are taken out.
- **Closing.** Tributary turns the microphone off, shows the real controller again, then unplugs the virtual one.
- **After a crash** the real controller stays hidden over Bluetooth until Tributary starts again. The cable always works, because only the Bluetooth connection is hidden. The installer's uninstall step shows the controller again.

## 5. Order of work

1. **Controller first.** Virtual controller and hiding, in a development copy with its own data. Then play a real game with it. HidHide is installed here, so this step needs a Windows prompt and a restart. The installed Tributary is closed during tests, because only one copy can hold the virtual devices.
2. **Microphone** as an input, with the cable and Bluetooth switch.
3. **Settings and inputs** in both views, with the controls that exist and no change to the look, README, PRIVACY, ARCHITECTURE and third-party notices.
4. **All checks**, then a setup file to try. No release unless asked.

**Stop after step 1 and talk** if the game sees wrong presses, if it adds more than 5 ms delay, or if Windows becomes unstable.

## 6. Tests

- Microphone frames never change the state of the virtual controller. This is the test that matters most.
- Reports convert both ways, checksums match, broken and short reports are dropped.
- Game reports lose their microphone fields and keep the rest.
- The USB/IP client in the tests plugs in the virtual controller, reads its descriptors and its state.
- Sound cards and controller run side by side without gaps in the audio.
- Missing frames become silence, never old sound. No allocation on the audio thread.
- By hand: one hour of play with voice chat, controller off and on, cable in and out, sleep, Tributary closed during a game.

## 7. Risks

- **Blue screens.** Two kernel drivers instead of one. usbip-win2 has known faults around plugging in, so the existing rules stay.
- **Anti-cheat.** Some games may refuse a hidden or virtual controller. Only trying each game tells.
- **Memory Integrity.** HidHide has to load with it on, and 1.5.230 did. It is never switched off for this.
- **Delay.** One more step for every press. Measured in step 1.
- **Protocol.** Found by the community, not published by Sony. A firmware update could change it.

## 8. Not in the first version

Sound from the controller's speaker or headphone jack, HD haptics, more than one controller, DualSense Edge, and the controller's mute button.
