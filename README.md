# Tributary

**A free, open-source audio mixer for Windows.** Give your game, music, voice chat and microphone a fader each, then decide what you hear and what everyone else hears.

![Licence: MIT](https://img.shields.io/badge/licence-MIT-ff5c9e) ![Windows 10 and 11](https://img.shields.io/badge/Windows-10%20%7C%2011-ff9d47) ![.NET 10](https://img.shields.io/badge/.NET-10-b3a7ae)

![Tributary in Scene view: a strip with a fader for every sound, your own mixes in pink and the mixes for others in orange](docs/images/scene-view.png)

- **A fader for every app.** Turn the music down without touching the game.
- **Separate mixes.** Your friends hear your voice, your stream hears your voice and the game, and you hear everything.
- **One virtual device, no cables.** Pick *Microphone (Tributary)* in Discord, OBS or a game, and it carries the mix you made for it.
- **A studio on your microphone.** One switch, **Enhance voice**, takes out noise and room echo and evens out tone and level. Or do it yourself with noise removal, gate, equaliser, compressor and de-esser.
- **Your wireless controller as a microphone.** The microphone of a [DualSense](#wireless-dualsense) works over Bluetooth, also while you play with it.
- **Short delay.** About 20 ms from microphone to headphones, measured on one PC. [Noise removal](#6-make-your-voice-sound-good) and Enhance voice add 11 to 70 ms, depending on the kind you choose.

**Pink is what you hear. Orange is what others hear.** That holds everywhere in the app.

[Install](#install) · [Updates](#updates) · [How to use it](#how-to-use-it) · [Two views](#two-views) · [All features](#all-features) · [Fixing problems](#fixing-problems) · [Build it yourself](#build-it-yourself)

## Install

1. Download `Tributary-Setup.exe` from the [latest release](../../releases/latest) and run it. You need 64-bit Windows 11, or Windows 10 version 2004 or later.
2. The setup isn't [code-signed](#code-signing-policy) yet, so Windows may say it "protected your PC". Choose **More info**, then **Run anyway**.
3. Open Tributary from the Start menu.

The setup is about 8 MB and needs no administrator rights. It downloads only what your PC doesn't have yet, straight from Microsoft: .NET 10 (76 MB) and WebView2 (295 MB). Most Windows 11 PCs already have WebView2.

<img src="docs/images/installer.png" width="598" alt="The setup while it downloads: every part with its state, the data rate, the internet speed and the time left">

It needs internet only if something is missing. If it can't get .NET, it stops and changes nothing. A PC without .NET 10 gets it in Tributary's own folder.

### Updates

After every start and then once a day, Tributary asks GitHub whether there is a newer version. If there is, an **Update** button appears in the top bar. Press it and choose **Update now**: Tributary downloads the new version, checks its SHA-256 and installs it. The sound stops for a few seconds, then the window comes back. Your mixes and settings stay.

Nothing about you or your PC is sent, see [Privacy](docs/PRIVACY.md). Under **Settings > Updates** you can look for a new version at once, or keep Tributary from looking by itself.

Version 1.0.0 can't do this yet. If you have it, run the new setup once.

## How to use it

### 1. Say where you listen

The first start asks for your headphones or speakers and your microphone.

<img src="docs/images/setup.png" width="540" alt="The first start: choose where you listen, choose your microphone, and install the virtual device">

**Install** adds Tributary to Windows as a sound device. This is what lets apps play into the mixer and lets other apps use your mix as a microphone. Windows asks for permission once, and this step needs internet too.

> [!WARNING]
> The device uses a third-party driver that has caused blue screens on some PCs. Save your work first, and read [about the driver](#about-the-driver). You can skip this step and add the device later under **Settings**.

### 2. Let Windows play into the mixer

Under **Settings > Tributary in Windows**, switch on the first two. From then on, every app arrives in the input called **Everything else**.

<img src="docs/images/windows.png" width="480" alt="Switches that make Tributary the default output and the default microphone in Windows, and one for the wireless DualSense">

When you close Tributary, Windows goes back to your own device. Switch on **Start with Windows** to always have your mix.

### 3. Give an app its own fader

Open **Apps** and press **Own input** beside an app. It leaves *Everything else* and gets its own fader, effects and routes.

![The list of apps, each with a volume, an output device and a button to give it its own input](docs/images/apps.png)

You can also press **+** at the top of the inputs and choose a microphone, an app, everything playing on a device, the soundboard or a file player.

<img src="docs/images/add-sound.png" width="440" alt="The Add a sound window, with microphones, apps, devices and built-in sources">

### 4. Choose who hears it

Every strip has a button for each mix. Click to connect, and click again to cut.

| Buttons | Mix | Who hears it |
|---|---|---|
| **A1** to **A5**, pink | Your headphones and speakers | You |
| **B1**, orange | Microphone (Tributary) | Your call or game chat |
| **B2** and **B3**, orange | Two more microphones, off until you switch them on in Settings | A stream or a recording, for example |

A typical setup:

| Sound | A1, you | B1, your call | B2, your stream |
|---|:-:|:-:|:-:|
| Microphone | | ● | ● |
| Game | ● | | ● |
| Music | ● | | ● |
| Voice chat | ● | | |

Leave the voice chat out of B1, or your friends hear themselves.

### 5. Pick the microphone in your other apps

In Discord, OBS or your game, choose **Microphone (Tributary)** as the microphone. To check what others get, press the headphones button on a B mix, and you hear that mix instead of your own.

### 6. Make your voice sound good

The quick way: select your microphone and switch on **Enhance voice**. It takes out noise and room echo, brings the tone of a dull, boomy or thin microphone closer to a good one, keeps your voice equally loud and softens sharp S sounds. It takes a few seconds of talking to get to know your voice. Everything happens on your own PC.

In our test with 24 recordings from echoey rooms and uneven microphones, the quality score (DNSMOS overall, 1 to 5) rose from 2.10 to 3.27. Their loudness was up to 23 dB apart before and about 3 dB after. It can't bring back what a microphone never picked up, so a very dull one stays a little dull.

Or shape it yourself: choose one of the **Voice presets**: *Clean voice*, *Podcast*, *Noisy room* or *Telephone*. Then change what you like. Drag the dots on the equaliser, and watch your voice behind them.

![The details of a microphone: the list of effects, Enhance voice switched on with a live spectrum, and where the sound goes](docs/images/voice.png)

**Noise removal** comes in three kinds:

| Kind | Takes out | Holds the microphone back by |
|---|---|---|
| **Best** | The noise behind a voice, also keyboards, traffic and barking dogs | About 70 ms |
| **Quick** | The same, but a bit more noise stays | About 30 ms |
| **Light** | Steady noise such as fans and hiss. Also for music, games and older PCs | 11 ms |

Best and Quick are a neural network that runs on your own PC, on the processor. Nothing is sent anywhere. Best took about 10% of one core on one PC. If yours is too slow, Light takes over. With Best and Quick, Tributary takes the microphone without Windows' own noise removal, so it isn't cleaned twice.

In our test with 24 noisy recordings, the quality score (DNSMOS overall, 1 to 5) rose from 2.59 to 3.39 with Best, 2.95 with Quick and 2.69 with Light. The clean originals scored 3.34.

### 7. Save it as a scene

<img src="docs/images/scenes.png" width="318" align="right" alt="The scene menu, with Default, three saved scenes and a box to save a new one">

A scene remembers every level, route and effect. Save one for calls and one for streaming, then switch with a click, a keyboard shortcut or a MIDI button.

**Default** starts over and keeps your devices.

<br clear="right">

## Two views

Switch at the top left or press **V**. Both show the same mix.

**Scene view** is the picture at the top: a strip for every sound, with everything in reach. **Stream view** is the calm one. Sounds are on the left, listeners on the right, and each stream is as wide as its volume.

![Stream view: sounds on the left flow as pink and orange streams to the listeners on the right](docs/images/stream-view.png)

- Drag from the dot beside a sound to a listener to connect them. Click a stream to cut it.
- Scroll on a stream to change only how much goes to that one place.
- Click a name to open a card with its settings, and the icon beside it to mute.

<details>
<summary>More pictures: a card in Stream view, and the white look</summary>

![Stream view with the card of the microphone open](docs/images/stream-card.png)
![Scene view in white](docs/images/scene-white.png)

</details>

## All features

**Sounds:** up to 16 inputs. Microphones, single apps, everything else, everything on a device, audio files, a 16-pad soundboard and test signals. Delete any of them, with Undo.

**Mixes:** 8, each to any output or virtual microphone, with a separate send level for every input.

**On microphones:** Enhance voice, one switch for a clean and even voice.

**Wireless DualSense:** the controller's microphone works over Bluetooth too, also while you play. [How to set it up](#wireless-dualsense).

**On every input:** noise removal, low cut, gate, 6-band equaliser, de-esser, compressor, limiter, warmth, pitch, pan and width, reverb, echo, and ducking, which turns the music down while someone talks.

**On every mix:** equaliser, compressor, limiter, delay to match a video, loudness in LUFS, and **Skip Windows' effects** with a choice of sample rate.

**Recording:** any mix, and each input on its own track, as 24-bit WAV. **Save last 60 s** keeps what just happened.

**Control:** shortcuts that work inside games, push-to-talk, MIDI knobs and buttons, the volume keys on any mix, and a [local API](#control-api).

**Your layout:** fold, widen, resize and move the strips in Scene view, change the size of everything, and choose black or white. Export the whole setup to a file and import it on another PC.

**Safety:** feedback loops are blocked, devices reconnect by themselves, and differences between their clocks are corrected with clean resampling. Limiters hold the true peak, not only the samples.

### Keys in the window

| Key | Does |
|---|---|
| **V** | Switch the view |
| **M**, **S** | Mute or solo what is selected |
| Arrow keys | Select another input or mix |
| **Delete**, **Ctrl+Z** | Delete an input, and bring it back |
| **Ctrl+Shift** and arrows | Move an input or mix |
| **F** | Fold a strip in Scene view |
| **Ctrl** and scroll | Everything larger or smaller |
| **Shift** and drag | Fine adjustment |
| Double-click | Back to the standard value |

Solo only changes what you hear. Your call and your stream never notice.

Set shortcuts that work in other apps under **Shortcuts and MIDI**.

## Fixing problems

| Problem | Try this |
|---|---|
| **Thin or harsh sound** | Many PCs have effects such as DTS or Dolby in the audio driver, and they change everything after the mixer. Switch on **Skip Windows' effects** for that output. Other apps then can't play to that device directly, but they still play through Tributary. |
| **Crackling** | Switch on **Extra buffer** in Settings. It adds about 20 ms of delay. |
| **You hear yourself late** | *Best* noise removal and **Enhance voice** hold the microphone back by about 70 ms. Choose *Quick* under **Noise removal** for about 30 ms, or switch Enhance voice off and choose *Light* for 11 ms. |
| **You hear an app twice, or its fader does nothing** | The app plays straight to your speakers. Set its output to *Speakers (Tributary)*. Some apps only move after a restart. |
| **An app doesn't show up** | It appears once it plays a sound. Apps that take a device for themselves (exclusive mode) can't be captured. |
| **Others can't hear you** | Check that the microphone goes to **B1**, and that the other app uses *Microphone (Tributary)*. |
| **"Everything playing on a device" is quiet** | It may follow that device's Windows volume. Set the device to 100%. |
| **The DualSense microphone says "See Settings"** | Another program, often Windows itself, had the controller open before Tributary hid it. Press **Reconnect** under **Wireless DualSense** in Settings, then the PS button. |
| **The DualSense microphone is silent with the cable in** | The controller sends no sound over the cable while it is also connected over Bluetooth. Switch on [Wireless DualSense](#wireless-dualsense) to use it over Bluetooth, or disconnect the controller under Bluetooth in Windows. |
| **After a crash, games don't see the DualSense** | Open Tributary again. Until then the controller only works with the cable, because its Bluetooth connection stays hidden. |
| **A game sees two controllers, or doesn't start** | See [Wireless DualSense](#wireless-dualsense). |
| **You closed the window and it is still running** | It stays in the system tray. Right-click the icon and choose **Quit**. |

## About the driver

*Speakers (Tributary)* and *Microphone (Tributary)* need a driver, and Windows only loads signed ones. Tributary uses [usbip-win2](https://github.com/vadimgrn/usbip-win2) 0.9.8.1, an open-source project that is signed for Windows. It isn't part of the setup file: if you press **Install**, Tributary downloads the official release and checks its SHA-256.

- **Known risk:** this version has caused blue screens on some PCs ([issue 209](https://github.com/vadimgrn/usbip-win2/issues/209)). Tributary avoids the mode where that was reported, plugs the device in once, and unplugs it only while it is silent. That lowers the risk but can't rule it out.
- Whether every anti-cheat accepts the driver is unknown.
- The driver adds a Windows task that unplugs everything at shutdown. Settings offers to switch it off, because Tributary already unplugs its own device.
- The device exists only while Tributary runs.

**Without the driver** you can still mix, record and use effects. Apps then also keep playing on their own device, and other apps can't use your mix as a microphone.

## Wireless DualSense

Windows can't use the microphone of a PlayStation 5 controller over Bluetooth. Tributary can. It is off until you switch it on.

<img src="docs/images/dualsense.png" width="426" alt="The Wireless DualSense switch in Settings, switched on, with the line: Your controller is connected">

1. Install Tributary's device first, under **Settings > Tributary in Windows**.
2. Switch on **Wireless DualSense** there, press **Install**, and restart Windows.
3. Connect the controller over Bluetooth, add a sound, and choose **DualSense microphone**. You can plug in the cable to charge: the microphone stays on Bluetooth while that is connected. Without Bluetooth, the same input uses the cable.

Over Bluetooth, games would read the microphone's data as button presses. So Tributary hides the real controller from them and shows them a wired DualSense in its place. Buttons, sticks, touchpad, motion, rumble, triggers and lights pass through. You can switch the controller off and on, and both come back by themselves. When you close Tributary, everything is as before.

- **A second driver.** [HidHide](https://github.com/nefarius/HidHide) 1.5.230 does the hiding. It is open source and signed by Microsoft. Tributary downloads the official release and checks its SHA-256.
- **Anti-cheat.** Some games may refuse to start with a hidden or a virtual controller, and nobody can promise how an anti-cheat treats them. Try a game without anti-cheat first. If a game complains, switch **Wireless DualSense** off and close Tributary, or uninstall HidHide.
- **With the cable in,** a game may see two controllers, because only the Bluetooth connection is hidden.
- **Not possible yet:** the controller's speaker and headphone jack, HD haptics, the DualSense Edge, and more than one controller.
- **New.** It has been tried with one controller on one PC. There, buttons arrived less than 5 ms later and the microphone was about 60 ms behind. Waking the PC from sleep hasn't been tried yet. Please [report](../../issues) what doesn't work.

## Uninstall

1. If you installed the device, press **Remove** under **Settings > Tributary in Windows**, then restart Windows. This removes the driver only if Tributary installed it.
2. Uninstall Tributary under **Windows Settings > Apps**.
3. If you used the wireless DualSense, uninstall **HidHide** there too, then restart Windows.

Your settings stay in `%APPDATA%\Tributary`. Delete that folder if you don't want them any more.

## Limits

- No ASIO, VST plugins, surround or network audio.
- The mixer works in stereo at 48 kHz. Outputs can run at another rate, but that adds no detail.
- Shortcuts aren't kept from other apps, so the game in front receives the key too.
- *Everything else* leaves a few sounds out once other apps have their own inputs: Windows' own sounds, and a launcher that started one of those apps.
- The setup is for 64-bit Intel and AMD PCs. It hasn't been tested on Windows on Arm.

## Control API

For scripts and stream decks on the same PC. It only answers on `localhost` and needs the token from `%APPDATA%\Tributary\api-token.txt`. The port is 47800, or the next free one.

```powershell
$h = @{ 'X-Token' = (Get-Content "$env:APPDATA\Tributary\api-token.txt") }
Invoke-RestMethod http://localhost:47800/api/cmd -Method Post -Headers $h -Body '{"c":"set","path":"strips.0.mute","value":true}'
```

Everything you see in the window is a setting with a path like that one. `GET /api/state` lists them all.

## Build it yourself

You need Windows and the [.NET 10 SDK](https://dotnet.microsoft.com/download).

```powershell
dotnet build Tributary.slnx
dotnet test Tributary.slnx
```

- **Run it:** press F5 in VS Code. It uses a data folder of its own, so your real settings stay untouched.
- **Make the setup file:** install [Inno Setup 6](https://jrsoftware.org/isinfo.php), then run `powershell -ExecutionPolicy Bypass -File tools/build-installer.ps1`. The first run downloads about 76 MB. The result is `dist/Tributary-Setup.exe`.
- **On GitHub:** every change is built and tested there too, and the setup it makes is kept with each run under [Actions](../../actions).
- **How it works:** [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md). The interface is plain JavaScript without a build step, described in [DESIGN.md](DESIGN.md). Ideas for later are in [docs/ROADMAP.md](docs/ROADMAP.md).

Bug reports and pull requests are welcome. Please say which Windows version and audio device you use, and run the tests before you send a change. [CLAUDE.md](CLAUDE.md) has the rules the code follows. The most important one: nothing on the audio thread may allocate memory or wait.

## Code signing policy

Releases up to 1.3.1 aren't signed. For later ones, Tributary is applying for free code signing provided by [SignPath.io](https://signpath.io), certificate by [SignPath Foundation](https://signpath.org).

- **Committer, reviewer and approver:** [MattBiban](https://github.com/MattBiban)
- **Where later releases are built:** on GitHub, from the code in this repository. Every build is listed under [Actions](../../actions).
- **Privacy:** [what Tributary contacts, and when](docs/PRIVACY.md)

## Licence

[MIT](LICENSE). Use it, change it and share it, also commercially. The software Tributary builds on is listed in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md). The neural network for noise removal is DPDFNet by Ceva, under Apache 2.0.

If you know Voicemeeter, you'll recognise the A and B mixes. Tributary is written from scratch and isn't connected to VB-Audio. The names in the pictures are examples, and belong to their owners.
