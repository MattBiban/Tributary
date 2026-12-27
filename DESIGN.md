---
name: Tributary
description: One mixer, two views, in satin metal. Pink is what you hear, orange is what others hear.
colors:
  desk: "#0b090b"
  well: "#060506"
  plate: "#141214"
  raise: "#1d1a1d"
  lift: "#2b272b"
  text: "#f6eff3"
  dim: "#b3a9af"
  faint: "#968c93"
  off: "#82797f"
  foam: "#d6b0c4"
  pink: "#ff5c9e"
  orange: "#ff9d47"
  ink: "#1a0610"
typography:
  title:
    fontFamily: "Funnel, Segoe UI, sans-serif"
    fontSize: "24px"
    fontWeight: 600
  name:
    fontFamily: "Funnel, Segoe UI, sans-serif"
    fontSize: "15px"
    fontWeight: 500
  body:
    fontFamily: "Funnel, Segoe UI, sans-serif"
    fontSize: "13.5px"
    fontWeight: 400
    lineHeight: 1.4
  note:
    fontFamily: "Funnel, Segoe UI, sans-serif"
    fontSize: "12.5px"
    fontWeight: 400
rounded:
  control: "9px"
  icon: "11px"
  sheet: "20px"
---

# Design System: Tributary

## Overview

The same mixer has two views, one click or the **V** key apart. The app opens the one used last.

- **Scene view** is for reach. Every sound and mix has a strip with all its controls on it. Its design is in `docs/SCENE-VIEW.md`.
- **Stream view** is for calm. Sounds stand on the left, the places that hear them on the right, and a stream runs between each pair that is connected. The rest of this file describes it.

Both follow the rules for colour and the do's and don'ts below. The person using them is in a game, a call or a stream and looks for a second.

## Colors

Colour carries meaning, in both views. If a colour isn't answering a question below, it doesn't belong. The values are Stream view's; Scene view has its own shades of the same four.

| Black | White version | Means |
|---|---|---|
| Pink `#ff5c9e` | `#e0186f` | You hear this: A mixes, live signal, switched on |
| Orange `#ff9d47` | `#c25000` | Other people hear this: B mixes and Microphone (Tributary) |
| Near white `#f6eff3` | Plum `#35091f` | Clipping, or muted by hand |
| Grey `off` | Grey `off` | Silent, switched off, or cut by a solo |

- Each view's `style.css` holds its tokens. `.light` swaps their values for the white version and nothing else.
- `--now` holds the current signal colour. A `.b` ancestor turns it orange, so controls inside never pick a colour themselves.
- A sound that only others hear, such as a microphone, has an orange level.
- In Stream view, `pink`, `orange`, `off` and `foam` must stay six-digit hex values: `streams.js` mixes them on the canvas.
- Text needs 4.5:1 in both versions, also on the lightest point of a sheen.

## Material

Both views are made of one material: satin metal, dark and anodised in black, light aluminium in white. Light falls from above. That gives every surface a fine light edge on top and a soft shade below, and it is always quiet enough to miss.

| Token | For |
|---|---|
| `--face` | The desk: two broad, faint bands of light across the whole window |
| `--sheet` | A plate that lies on it, such as a card, a menu or a dialog: lighter at the top |
| `--sheen` | A control: buttons, menus, the chosen tab |
| `--lit` | A control that is on, in pink, orange or white |
| `--rim`, `--press`, `--sink`, `--slab` | Edges: standing up, pushed in, cut out, and the edge of a plate |
| `--grip`, `--groove` | The handle of a slider, and the track it runs in |

- Metal is neutral, with only a trace of plum. It never leans to pink or orange, because those are signal.
- The sheen lies over the colour as a `background-image`. Change only `background-color` for hover and on, or the finish disappears. The `background` shorthand wipes it, which is right for things that lie flat.
- What you push stands up (`rim`) and goes in when pressed (`press`). What holds a value or a level is cut out (`sink`). Words and icons that work as a button have no body.
- In white, `--lit` only darkens: white text on pink has no contrast to spare.
- States ease in 0.2 s. `rim`, `press` and `sink` list their shadows in the same order, so one can turn into another.
- Sizes and shapes come first. The finish follows them and never adds a line, a screw or a label.

## Typography

Stream view uses Funnel Sans, shipped with the app (SIL Open Font License, `ui/FunnelSans-OFL.txt`). Scene view uses Bahnschrift, which ships with Windows. Numbers are always tabular.

## Layout

- A 56 px bar: the view switch and scenes on the left; delay, pages and recording on the right.
- The mixer: sounds left, streams in the middle, listeners right. Rows shrink from 76 to 46 px as inputs are added, then the column scrolls.
- A mix is on screen when it has a device or something plays into it. The others wait behind **Add an output**.
- Clicking a name opens a card beside it. **All settings** opens a page with the whole chain, graphs and routing.
- Apps, Sounds and Settings are pages too. Escape always goes one step back.
- The size of everything is a setting (70 to 140%) that counts for both views. Smallest window: 900 x 620.

## Streams

- The width of a stream is the volume that is set. The bright part inside is how loud it is right now, travelling from left to right.
- Drag from the dot beside a sound to a listener to connect them. Click a stream to cut it; Undo brings it back. Scroll on a stream to change how much of the sound goes there.
- A lit stream has a narrow satin highlight along its upper half, as light from above gives.
- Pointing at a sound or a listener lights up its own streams and dims the rest, in a short fade.
- Nothing is drawn while nothing moves. Under reduced motion the light doesn't travel.

## Components

- **View switch:** in the same place in both views, right after the name of the app.
- **Levels and sliders:** a thin groove with a small metal handle. Drag, wheel, arrow keys, double-click to reset, Shift for fine moves. A click never makes a volume jump. Inside a list that scrolls, the wheel scrolls the list.
- **Mute:** the icon beside a name. Muted by hand is a solid block with the icon struck through.
- **Notes** beside a name are two or three words. The card has the full sentence and says what to do.
- **Solo:** the streams of every other sound to you turn grey. Their orange streams stay lit, because solo never changes what others hear.
- **Delete and cut:** act at once and offer Undo. Buttons that can't be undone ask on the first click and act on the second.

## Do's and Don'ts

- Do use pink only for live signal, switched-on controls and the one main action, and orange only for what others hear.
- Do name controls by what they do, and say how to recover in errors.
- Do offer every setting in both views.
- Do use the material tokens for a new surface, and check it in black and white.
- Don't put strips, knobs or route buttons into Stream view, or streams into Scene view. Each is good because it isn't the other.
- Don't use orange for warnings. A problem is written out.
- Don't add another accent colour, a glow, or a gradient on text.
- Don't add textures, brushed lines, noise or coloured metal.
- Don't put a filter, a blur or a large shadow on anything that moves with the sound, and don't animate a gradient. The mixer runs beside games.
- Don't use emoji or symbols as icons; draw them in `ICONS` in `base.js`.
- Don't insert text with `innerHTML`; use `h()`.
