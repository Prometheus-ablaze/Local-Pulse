# Design System: Local Pulse

Direction: **the chart recorder**. Grey first, colour with purpose. The source of truth is
`src/LocalPulse.App/Themes/Palette.*.xaml` (colours) and `Theme.xaml` (type and controls).

## Colour

| Key | Light | Dark | Use |
|---|---|---|---|
| Paper | #F3F5F1 | #151A17 | Window and rail |
| Sheet | #FFFFFF | #1C221F | Content surface |
| Graphite | #1D2924 | #E6ECE8 | Text |
| Pencil | #5E6B64 | #A3B0A8 | Secondary text, axis labels |
| Trace | #34413B | #C3CEC7 | Chart lines and the lead bar |
| Pulse | #1F6B47 | #6CC596 | Selection, focus and the primary action only |
| Signal | #B85F00 | #E39A3B | Readings at or above a threshold only |

Both palettes define the same keys. The palette loads before the theme and follows the
Windows app mode each time the dashboard opens. Colour is never the only cue.

## Type

Bahnschrift (ships with Windows) for the headline, readings and table numbers, with tabular
figures. Segoe UI for everything else. Scale: 12, 14, 16, 18, 24, 30.

## Layout

A left rail of tabs, each showing its own live reading where it has one, beside one content
sheet. Titles state the finding ("chrome holds the most private memory at 3.1 GiB"), not the
topic. Resources stack as small multiples on one time axis with a fixed 0 to 100% scale.

## Rules

- A missing reading is a gap or an em dash, never zero.
- Bars start at zero and carry a direct value label; only the lead bar is dark.
- Local Pulse is listed but never ranked.
- No shadows, gradients or decorative images. No motion that the user did not cause.
- Keyboard focus is always visible, and every tab has a shortcut.
- Never claim a speed-up.
