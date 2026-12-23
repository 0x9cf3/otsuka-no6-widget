# Otsuka No.6 Desktop Widget

A fan-made Windows 11 desktop widget inspired by the **Otsuka Lotec No.6**, a mechanical watch from Tokyo that tells time with two retrograde hands, like a pressure gauge. The widget follows your PC clock and moves the way the real watch does.

<p align="center">
  <img src="docs/screenshot.png" width="420" alt="Widget showing 9:10 on the 25th">
</p>

## How it works

| Element | Behaviour |
|---|---|
| **Minute hand** (long) | Sweeps the outer 0–60 scale, rests on 60 for the last seconds of the hour, then snaps back to 0 in about a tenth of a second |
| **Hour hand** (short) | Sweeps the inner 0–12 scale, then snaps back to 0 at 12 o'clock together with the minute hand |
| **Seconds disc** | Slotted silver disc, recessed under the dial. Its lower rim shows through the round window and makes one turn per minute |
| **Retrograde cams** | The brass and bronze arms behind the window move with the minute hand and drop back with it |
| **Beat rate** | 28,800 vph, the beat rate of the MIYOTA 9015: 8 small steps per second, like a mechanical movement |
| **Date** | Funnel-shaped aperture on the right with tilted numerals, rolls over at midnight |
| **Startup** | Hands sweep up from zero to the current time, as if the watch is being set |

<p align="center">
  <img src="docs/seconds-window.png" width="300" alt="Seconds disc and retrograde cams behind the window">
  &nbsp;
  <img src="docs/bezel-detail.png" width="300" alt="Brushed case ring, screws and crown">
</p>

## Install

1. Download `OtsukaNo6-Widget.zip` from the [Releases](../../releases) page and unzip it anywhere.
2. Double-click `OtsukaNo6.exe`.
3. Right-click the watch and choose **Start with Windows** to keep it on your desktop.

It needs nothing else. It uses .NET Framework 4.x, which every copy of Windows 10 and 11 already has.

## Controls

| Action | What it does |
|---|---|
| Drag | Move the widget |
| Ctrl + mouse wheel | Resize |
| Right-click | Menu: size presets, always on top, lock position, start with Windows, demo mode, close |
| **Demo mode** | Runs time 240× faster, so you can watch the sweep and the snap-back every 15 seconds |

Settings are saved in `%LOCALAPPDATA%\OtsukaNo6Widget\settings.txt`.

## Build from source

No SDK or Visual Studio needed. The C# compiler ships with Windows:

```
build.cmd
```

This produces `OtsukaNo6.exe` next to the source. The whole widget is one file, `OtsukaNo6.cs`, written in WPF and drawn entirely in code with no image assets. The metal is shaded pixel by pixel at startup and the dial text is stroked from traced centre lines. The shading uses small tables of brightness and colour values measured from the watch's photo on the [GPHG site](https://www.gphg.org/en/watches/no-6). The photo itself is not included.

To render a still image without opening the widget:

```
OtsukaNo6.exe --render out.png 09:10:30 25 760
```

The arguments are the output file, the time (`HH:mm:ss`), the day of the month and the image height in pixels.

## Dial text

| Text | Reading | Meaning |
|---|---|---|
| 6号 | roku-gō | No. 6 |
| 機械式 | kikai-shiki | Mechanical |
| 豊島 東京 | Toshima, Tōkyō | Toshima, Tokyo |
| 大塚ローテック製 | Ōtsuka Rōtekku sei | Made by Otsuka Lotec |
| 日常生活防水 | nichijō seikatsu bōsui | Water resistant for everyday use |

## The real watch

The Otsuka Lotec No.6 uses a MIYOTA 9015 automatic movement with an in-house retrograde module: 26 jewels, 28,800 vph and about 40 hours of power reserve. If you like this widget, look at the real thing at Otsuka Lotec.

## Support

This widget is free and always will be. If it's useful to you, you can buy me a coffee:

[![Support me on Ko-fi](https://ko-fi.com/img/githubbutton_sm.svg)](https://ko-fi.com/petevegas)

## Disclaimer

This is an unofficial fan project for personal desktop use. It is not affiliated with, endorsed by or connected to Otsuka Lotec. The original watch design and the name belong to their owners. The code in this repository is licensed under the MIT License. That license covers the code only, not the watch design.

## Known limitations

- **Win+D** (show desktop) hides the widget like any other window. Turn on **Always on top** if you want it to stay visible.
- The power reserve isn't simulated. The real watch has no indicator for it.
