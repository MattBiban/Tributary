---
version: 1
slug: "src-tributary-app-ui-index-html"
primary_target: "src/Tributary.App/ui/index.html"
related_targets: []
---

# Mixer window, Stream view

- **Scope and mode:** the Tributary window in Stream view. Operate.
- **Audience and job:** one person mid-game, mid-call or mid-stream. Find a sound, read a level, mute, change who hears what, in under two seconds.
- **Two views:** this brief is for Stream view. Scene view (`ui/scene/`, described in `docs/SCENE-VIEW.md`) came back at the user's request because everything there is in reach, with a switch between the two.
- **Pinned by the user:** the earlier desk of strips was too cluttered and too close to Voicemeeter, so the design is our own, and smaller on screen. Chosen from three working sketches: **Streams**, at the size of the sketches. Black and pink with orange stays, and so does the white switch, deleting every input, and the Default scene.
- **Must not change:** routing semantics, solo affecting A mixes only, no innerHTML, no build step, original drawing only.

## Direction contract

- **THESIS:** A dark river at night. Sounds on the left, listeners on the right, and the streams between them are the mixer. Refuses strips, knobs, fader caps and grids of numbered buttons.
- **OWN-WORLD:** Near-black with a trace of plum. Ribbons as wide as the volume that is set, with light inside as loud as the sound is. Thin bars with small white handles. Funnel Sans. Pink is what you hear, orange is what others hear.
- **STORY:** The user sees what is playing and where it goes without reading anything, drags to connect, clicks to cut, and opens a card for the rest.
- **FIRST VIEWPORT:** A 56 px bar, then names, volumes and streams. No panels, no borders.
- **FORM:** Picked by the user from the sketches, so there is no seed key. Signature interaction: pulling a new stream from a sound to a listener.
- **FINISH:** Checked on 2026-12-26 in black and white from 900 to 1920 px wide. Recorded in `DESIGN.md`. The app icon is drawn by `tools/make-icon.py`.
