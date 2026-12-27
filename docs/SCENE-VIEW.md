# Scene view

A desk of dark satin metal in a dim room. It stays dark until sound arrives. The person using it is in a game, a call or a stream and looks at it for a second, so colour is reserved for one question: who hears this?

`ui/scene/style.css` holds the tokens, and `.light` swaps their values for the white version and nothing else. The rules that count for both views, and the metal they are made of, are in `DESIGN.md`.

## Colors

Colour carries meaning. If a colour isn't answering a question below, it doesn't belong.

| Black | White version | Means |
|---|---|---|
| Hot pink `#ff4f9a` | Pink `#e0186f` | You hear this: A mixes, live signal, switched on |
| Orange `#ff9440` | Burnt orange `#b84a00` | Other people hear this: B mixes and Microphone (Tributary) |
| Near white `#f7eef2` | Plum ink `#3a0a21` | Clipping, muted by hand, or the selected channel |
| Grey `off` | Grey `off` | Silent, switched off, or cut by a solo |

- `--now` holds the current signal colour. A `.b` ancestor turns it orange and `.muted` turns it grey, so controls inside never pick a colour themselves.
- An input's fader and meter are orange when only others hear it, such as a microphone, or when the faders show a B mix. The rest of the strip keeps its meaning.
- Names and letters in a signal colour, such as A1, use `--say`: the same colour, a shade darker in the white version so it can be read.
- Text on pink or orange is `ink`. Text on grey is `text`, so a muted channel still shows where it will go.
- Text needs 4.5:1 in both versions, also on the lightest point of a sheen.

## Typography

Bahnschrift, the DIN lettering of equipment panels, which ships with Windows. Channel strips use a condensed width to fit names. Numbers are always tabular.

## Layout

- 48 px bar, then the desk (inputs left, mixes right), then the details.
- Inputs sit in two groups, **Inputs** and **Virtual inputs**. Mixes sit in **You hear** and **Others hear**; a mix with no device folds to a slim column. Mixes can be reordered within their group, but keep their letters and their place in the route buttons.
- Lanes share the window's width: 128 to 186 px for an input, 112 to 140 px for a mix (`spread()` in `scene/mixer.js`). Below the minimum, the desk scrolls sideways.
- A strip reads top to bottom: lane bar, name, source, note, controls, fader, level, routes (A above B), then mute, solo and mono.
- Faders on all inputs start and end on the same line. Mixes have a line of their own. A note always has its own row for this reason, and the controls above have one height on all strips. Notes are two or three words; the tooltip has the full sentence.
- The controls grow in steps with the room there is: buttons and knobs, then the pad, then effects or app volumes. A container query on the desk picks the step, and one on `.shape` hides what doesn't fit.
- Details are open by default and close with the arrow or a click on the open tab.
- Below 1240 px the bar shortens its labels. Smallest window: 900 x 620, where the desk scrolls sideways.

## Elevation & Depth

The desk is one sheet of metal. Two faint bands of light run across all of it, and the strips are parted by a seam: a dark line with a light edge beside it (`--seam`, `--catch`). The selected strip is a plate that lies a little higher.

- **Cut out:** wells hold anything that carries a level or a value: source, pad, meter, graph and text box. They are near black, or grey in white, with a soft shade along the top.
- **Standing up:** buttons have a light top edge and a short shadow, and go in when pressed.
- **Machined:** fader caps have a hollow across the middle with the signal line in it (`--cap` over `--capface`). Knobs are turned discs with light on two sides (`--turned`). The number stands on the disc, so the disc stays dark enough to read it.
- Pop-ups use an `edge` border, a light top edge and a short shadow. No glows.

## Components

- **Faders:** a 6 px track with a tick at 0 dB, a 36 x 23 px cap, and the meter with its scale beside it. The line on the cap and the track below it light up while sound passes. The level stands below and can be typed.
- **Sliders:** a groove with a small metal handle. Drag, wheel, arrow keys, double-click to reset, Shift for fine moves. Faders, knobs and pads all behave this way. Inside a list that scrolls, the wheel scrolls the list.
- **Knobs button:** hides knobs and pads on every strip. Each processing step then becomes one small button.
- **Lanes:** each has a bar with a grip, minimise, maximise and delete. Folded: 40 px with name, meter and mute, and one click opens it. Maximised: controls on the left, a fader of full height on the right. Every edge that resizes shows a white line on hover and resets on a double-click.
- **Motor faders:** when the mix view or scene changes, faders glide to their new places in 420 ms. This is the one authored motion, and it is off under reduced motion. Everything else only eases from one state to the next.
- **Colour pad and equaliser knobs:** the same three tone settings. The pad says "Custom tone" when its dot sits in the middle but tone is applied.
- **Strip identity:** each channel has an icon, not a colour.
- **Meters:** pink or orange, then white from -0.1 dB. Clipping also puts a bar above the meter. An empty meter keeps an outline, so it shows on black. The thin line on the left is how far the channel is being turned down.
- **Solo:** the A routes of every other input turn grey. Their B routes stay lit, because solo never changes what others hear.
- **Delete:** acts at once and offers Undo. Buttons that can't be undone ask on the first click and act on the second.

## Do's and Don'ts

- Do use pink only for live signal, switched-on controls and the one main action, and orange only for what others hear.
- Do name controls by what they do, and say how to recover in errors.
- Don't use orange for warnings. A problem is written out, on a tinted line.
- Don't add another accent colour, a glow, or a gradient on text.
- Don't tint the metal, and don't give it a texture.
- Don't tell channels apart by colour.
- Don't use emoji or symbols as icons; draw them in `ICONS` in `base.js`.
- Don't insert text with `innerHTML`; use `h()`.
