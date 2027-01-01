<div align="center">

<img src="docs/icon.png" width="72" alt="">

# N20 Control

**Control your QCY MeloBuds N20 earbuds from your Windows laptop.**<br>
Noise cancelling, equalizer, battery, touch controls and a find-my-earbuds beep, in one small app that looks at home next to the clock.

[![Download](https://img.shields.io/github/v/release/redone310413/n20-control?label=Download&color=FF8832&style=for-the-badge)](https://github.com/redone310413/n20-control/releases/latest/download/N20Control.exe)
![Windows 10 and 11](https://img.shields.io/badge/Windows-10%20%7C%2011-0A74E8?style=for-the-badge)
[![MIT license](https://img.shields.io/badge/License-MIT-1CC98A?style=for-the-badge)](LICENSE)

<img src="docs/overview.png" alt="The full window and the small window of N20 Control, both showing noise cancelling set to Commute">

</div>

QCY has an app for phones but not for Windows. N20 Control fills that gap. Click its icon and a small window opens with everything you use daily; click the gear for the rest.

- **Small:** one file of about 0.2 MB. No account, no ads, no tracking.
- **Quick:** connects in about two seconds and uses no processor time while it waits.
- **Yours:** light or dark, any colour you like, five taskbar icons.

> Unofficial. Not made, endorsed or supported by QCY.

## What it does

| | |
|---|---|
| **Noise control** | Noise cancelling for five situations (Adaptive, Indoor, Noisy, Commute, Wind) in three strengths, plus Transparency and Off |
| **Battery** | Left, right and case, with charging shown; also live on the taskbar |
| **Equalizer** | Seven presets, or your own sound with ten sliders |
| **Touch controls** | Choose what a touch, double touch, triple touch and long press do on each earbud |
| **Find my earbuds** | Plays a loud beep in the left, right or both; remembers when, and if you allow it where, they were last connected |
| **Earbud settings** | Game mode, two devices at once, left/right balance, beep volume, sleep mode, sleep timer, automatic switch-off |

## A closer look

| Equalizer | Touch controls |
|:---:|:---:|
| <img src="docs/equalizer.png" alt="Equalizer page with presets and ten sliders"> | <img src="docs/touch.png" alt="Touch controls page with a list for each touch and earbud"> |
| **Find my earbuds** | **Earbud settings** |
| <img src="docs/find.png" alt="Find headset page with a Play sound button"> | <img src="docs/settings.png" alt="Earbud settings page with game mode, two devices and timers"> |

### Make it yours

Orange, yellow, green, blue, or any colour from the built-in picker, in light and dark.

<img src="docs/colors.png" alt="The small window in green, in light blue and in purple">

Pick how the battery looks on your taskbar. It turns red at 20%.

<img src="docs/taskbar.png" alt="Five taskbar icons: Earbuds, Ring, Percent, Bar and Badge">

<details>
<summary>All app preferences</summary>
<br>
<img src="docs/preferences.png" width="640" alt="App preferences page with appearance, colour, taskbar icon and update options">
</details>

## Install

1. Pair the earbuds in Windows **Settings > Bluetooth & devices**, if you haven't yet.
2. Download [**N20Control.exe**](https://github.com/redone310413/n20-control/releases/latest/download/N20Control.exe) and open it.
3. Windows may say it protected your PC, because the app isn't signed with a paid certificate. Choose **More info**, then **Run anyway**.
4. Choose **Install**. It installs just for you; no administrator needed.

To open it with one click, find N20 Control in the Start menu, right-click it and choose **Pin to taskbar**.

**Needs** Windows 10 (version 2004 or newer) or Windows 11, with Bluetooth.<br>
**Updates** install by themselves from this page. You can turn that off in App preferences.<br>
**Uninstall** in App preferences, or in Windows Settings > Apps.

## Questions

**It says "Sound only".**
The earbuds take orders from one app at a time. Close the QCY app on your phone completely and N20 Control reconnects by itself. Sound can stay connected to both.

**Noise cancelling jumps back to Off.**
The N20 only allows noise control while both earbuds are on. The app shows "Left earbud only" or "Right earbud only" when that's the reason.

**I can't see the icon next to the clock.**
Windows hides new icons. Open the **^** menu there and drag N20 Control onto the taskbar.

**Does it work with other QCY models?**
It's made for the MeloBuds N20 and only tested on that model (firmware 2.0.13).

**Found a problem?** [Open an issue](https://github.com/redone310413/n20-control/issues) and say which Windows version and earbud firmware you have. The firmware is shown at the bottom left of the full window.

## Privacy

The app talks to your earbuds and, for updates, to GitHub. Nothing else. "Remember the place" is off at first and keeps the location on your computer; only opening it in the map sends it to OpenStreetMap.

## For developers

C# and WPF on .NET Framework 4.8, which Windows already includes. Build it with any recent .NET SDK:

```
dotnet build src -c Release -o out
```

| Command | What it does |
|---|---|
| `N20Control.exe --demo` | Runs with pretend earbuds |
| `N20Control.exe --selftest <folder>` | Runs the checks and writes the results to an existing folder |
| `N20Control.exe --hwtest <folder>` | Tests noise modes and equalizer on real earbuds, then puts your settings back. Wear or take out both earbuds first |
| `N20Control.exe --pictures docs` | Draws the screenshots on this page again |
| `.\release.ps1 1.2.0 "What changed"` | Tests and publishes a new version |

Factory reset, clear pairing, renaming and firmware updates are blocked on purpose in [`src/Protocol.cs`](src/Protocol.cs).

**Checked on real earbuds:** connecting, battery, every noise mode and the equalizer. **Checked only with simulated earbuds so far:** changing touch controls and earbud settings, and the find beep. Reports are welcome.

Thanks to [PairFree](https://github.com/Omega-Destroyer/PairFree), [Orphion](https://github.com/hm-aktaruzzaman-mukdho/Orphion), [OpenQCY-Desktop](https://github.com/GiorgioRafael/OpenQCY-Desktop) and [qcy-melobuds-n50-protocol](https://github.com/victormrreis/qcy-melobuds-n50-protocol), whose public research documents the protocol. The code here is original.

[MIT license](LICENSE)
