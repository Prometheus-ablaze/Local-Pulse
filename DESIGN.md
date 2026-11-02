---
name: Local Pulse
description: A calm Windows worksheet for understanding local resource activity.
colors:
  bg: "#f5f6f2"
  surface: "#fff"
  ink: "#202d27"
  muted: "#5c6961"
  line: "#d5dcd5"
  accent: "#226343"
  soft: "#e9f0e8"
  warn: "#77500c"
  warn-bg: "#fff4d8"
  focus: "#276e50"
  control-border: "#a5b2a7"
  selected-border: "#b2c6b2"
  table-head: "#eef1eb"
  accent-hover: "#194e34"
typography:
  headline:
    fontFamily: '"Segoe UI", sans-serif'
    fontSize: "36px"
    fontWeight: 550
    lineHeight: 1.2
    letterSpacing: "-1.2px"
  title:
    fontFamily: '"Segoe UI", sans-serif'
    fontSize: "19px"
    fontWeight: 650
    letterSpacing: "-0.4px"
  body:
    fontFamily: '"Segoe UI", sans-serif'
    fontSize: "15px"
    lineHeight: 1.55
  label:
    fontFamily: '"Segoe UI", sans-serif'
    fontSize: "13px"
  reading:
    fontFamily: '"Segoe UI", sans-serif'
    fontSize: "36px"
    fontWeight: 500
    letterSpacing: "-1.5px"
rounded:
  control: "7px"
  surface: "12px"
spacing:
  small: "12px"
  medium: "20px"
  large: "24px"
  workspace: "28px"
  section: "40px"
components:
  button-primary:
    backgroundColor: "{colors.accent}"
    textColor: "{colors.surface}"
    rounded: "{rounded.control}"
    padding: "9px 16px"
  button-secondary:
    backgroundColor: "{colors.surface}"
    textColor: "{colors.ink}"
    rounded: "{rounded.control}"
    padding: "9px 16px"
  resource-selected:
    backgroundColor: "{colors.soft}"
    textColor: "{colors.ink}"
    rounded: "{rounded.control}"
    padding: "12px"
  monitor:
    backgroundColor: "{colors.surface}"
    rounded: "{rounded.surface}"
    padding: "26px"
---

# Design System: Local Pulse

## Overview

**Creative North Star: "The Windows Worksheet"**

A calm, light utility for reading resource activity and considering manual next steps. Clear labels, visible evidence and modest density make the interface familiar and usable offline. Functional charts carry the visual interest; imagery is unnecessary.

**Key Characteristics:**
- Warm neutral surfaces and restrained green selection.
- System typography, aligned numbers and visible controls.
- Evidence beside advice, with details available on demand.

## Colors

Primary green (`accent`) identifies selection, chart data, links and the report action. Pale green (`soft`) supplies selected and hover surfaces. Amber (`warn`, `warn-bg`) distinguishes evidence and notices without implying a diagnosis. Neutral `bg`, `surface`, `ink`, `muted` and `line` separate the worksheet, readings and supporting explanation.

## Typography

Segoe UI with a sans-serif fallback keeps all typography local. Headlines use moderate weight; section titles are compact and stronger. Readings and table numbers use tabular numerals. Supporting text ranges from 11px chart labels to 14px table and advice copy. The main headline reduces to 30px below the first breakpoint and 29px on narrow screens.

## Layout

Header, main and footer share a 1400px maximum width with 48px side padding. The activity panel and advice occupy a 1.7:1 grid with a 290px minimum advice column. Below 1000px they stack and side padding becomes 24px. Below 600px side padding becomes 18px, actions span the available width and the explanatory section stacks. Resource selectors retain three columns. Tables scroll within their container; drive summaries wrap in a grid with 240px minimum columns.

## Elevation & Depth

No shadows. White surfaces, pale selected fills and thin borders establish hierarchy. Advice and drive summaries use dividers rather than enclosing every item in a card.

## Shapes

Controls have gently rounded corners; major monitor and table containers use the larger surface radius. Borders remain thin and visible. The chart uses an unfilled line and dashed horizontal guides.

## Components

- **Actions:** bordered controls with a 44px minimum height. The report action is green with white text; other buttons use white or transparent surfaces. Hover fills are pale green, with a darker green report hover. Disabled controls reduce opacity to 0.55.
- **Resource selectors:** label, large reading and supporting explanation form one pressed-state button. Selection combines fill, border and `aria-pressed`.
- **Chart:** green 2px line, fixed percentage scale, time endpoints and an accessible description; it communicates measured history.
- **Process table:** muted tinted header, right-aligned numeric columns, left-aligned process names and horizontal separators.
- **Advice:** evidence leads into a short explanation and optional disclosure. Manual changes remain the user's decision.
- **Keyboard and motion:** a 3px green outline with 4px offset marks focus. Buttons transition background over 150ms ease-out; reduced-motion preferences remove transitions. Disclosure summaries have a 44px minimum height.

## Do's and Don'ts

- Do retain offline system fonts and functional charts.
- Do pair resource selection with a visible border and pressed state.
- Do keep evidence, limitations and manual suggestions readable.
- Don't introduce decorative imagery or shadows into the worksheet.
- Don't hide keyboard focus or turn missing readings into zero values.
