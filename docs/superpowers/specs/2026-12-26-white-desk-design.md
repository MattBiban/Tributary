# White desk

> Replaced in part on the same day: the user preferred the earlier black and pink look. The functions below still hold; the look, strip layout and colours are now in `DESIGN.md`.

Approved by the user on 2026-12-26: Voicemeeter Potato's virtual-input section on every strip, in white and pink, full height, details on demand, with a dark switch. All drawing and code is original.

## Strips

Two groups: **Inputs** (microphones and line inputs) and **Virtual inputs** (apps, everything else, device capture, files, soundboard, test signals). The group follows the source.

| Part | Inputs | Virtual inputs |
|---|---|---|
| Top | Icon, name, delete | same |
| Shaping | Colour pad (dark to bright, soft to present) | Equaliser knobs: treble, mid, bass, +/-12 dB |
| Dynamics | Comp, Gate, Noise knobs, 0 to 10 | |
| Effects | Reverb and Echo knobs | in the detail panel |
| Placement | pan in the detail panel | Position pad: left/right, front/rear |
| Apps | | Volume for every app playing into it |
| Fader | Tall fader, level in the round cap, live meter beside it | same |
| Buttons | A1-A5, B1-B3, Mono, Solo, Mute | A1-A5, B1-B3, M.C, Solo, Mute |

- The colour pad and the equaliser knobs are the same three tone settings, so nothing is hidden between the two views.
- Comp, Gate and Noise knobs move the existing settings. At 0 the step is off.
- **Rear** on the position pad is a stereo cue: darker, softer and wider, the way sound behind you is. There are no rear speakers in a stereo mix.
- **M.C** (mute centre) removes what is equal left and right above the bass, which is mostly voices.
- Delete is immediate, with Undo in the message.
- The scene menu starts with **Default**, which sets the mixer up afresh.

## Screen

The desk fills the window. The tab bar stays at the bottom. A tab, or double-clicking a strip, slides the detail panel up, and strips shrink to header, fader and buttons.

Every lane can be minimised, maximised, resized and moved, and the faders can be made longer or shorter (added on request the same day).

## Look

White paper, pink for what you hear, deep berry for what others hear, plum text. The dark version swaps the same tokens. Setting: `settings.dark`.

## Engine

New per input: `tone {bass, mid, treble}`, `depth` (-1 front to 1 rear), `noCentre`. All are free when at rest, allocation-free, and changes glide.

## One device instead of cables

Apps are captured one by one, so cables A to D are gone. One virtual device remains: **Speakers (Tributary)** as Windows' default output and **Microphone (Tributary)** for calls, carrying B1. An **Everything else** input takes every app without its own input. Microphones for B2 and B3 are a switch, off by default.

## Blue screens

The driver isn't ours, so the design avoids every risky path it has: only the receive mode its author confirms, one device instead of seven, plugged in once, and unplugged in silence on exit, sleep and shutdown. No design can bring the risk to zero while a third-party kernel driver is loaded.
