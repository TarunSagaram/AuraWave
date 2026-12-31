![AuraWave: your laptop lights, your way](docs/banner.png)

**Animated lighting for your ASUS ROG laptop, with a live preview and lights that dance to your music.**

[Download](https://github.com/TarunSagaram/AuraWave/releases) · [Install](#install) · [Build it yourself](#build-it-yourself)

## What you get

| Feature | |
| --- | --- |
| 🎨 **12 presets** | Aurora, Neon Tokyo, Lava, Ocean Waves, Candlelight and more. Recolor each with 12 palettes |
| 🎵 **Music Vibe** | Four styles that follow whatever your laptop is playing |
| 💻 **Live laptop view** | See the look on screen before it touches your lights |
| 🖌️ **Create your own** | Stack layers, light single lamps, pick any color, then save, export and share |
| 🎛️ **Easy tuning** | Speed, brightness and softness, with one click to reset |
| 🌙 **Runs quietly** | Sits next to the clock and keeps your lighting on while you use other apps |

### Pick a preset

![The preset gallery and the live laptop view](docs/presets.png)

### Turn on Music Vibe

![Music Vibe with its visualizer](docs/music-vibe.png)

- **Spectrum:** low to high notes across the keys, bass around the edge
- **Bass Pulse:** every beat spreads out from the middle
- **Flow:** colors speed up as the music builds
- **Stereo:** left and right speakers light their own side

### Create your own look

![The Create screen with layers and single lights](docs/create.png)

Click lights on the laptop, give them a color or gradient, and choose an effect: static, breathing, wave, color cycle,
flowing colors, comet, ripple and more. Stack up to 16 layers, with undo when something goes wrong. Your presets, music
setups and palettes live in `Documents\AuraWave\My presets` and can be exported as small `.aurawave` files.

> The Create screen is newer than release 1.0.0. Until the next release, [build it yourself](#build-it-yourself) to try it.

## Install

1. Download the zip from [Releases](https://github.com/TarunSagaram/AuraWave/releases) and unpack it somewhere permanent.
2. Open `AuraWave.App.exe` and turn on **Control my lights**.

The app is unsigned, so Windows may warn about an unknown publisher.

### Keep your lights while you use other apps

Opened this way, AuraWave has the lights only while its window is in front. To keep them in the background, Windows
wants the app registered as a package, and an unsigned package needs **Developer Mode**. That setting lets Windows
accept apps from outside the Store in general, so turn it on only if you're comfortable with that.

1. Turn on Developer Mode in Windows Settings (search for "developer").
2. In the unpacked folder, run `powershell -ExecutionPolicy Bypass -File register-app.ps1`.
3. Open AuraWave from the Start menu.
4. In **Settings > Personalization > Dynamic Lighting > Background light control**, drag AuraWave to the top.

To remove it, run `Get-AppxPackage AuraWave.App | Remove-AppxPackage` and delete the folder.

## Supported laptops

| Laptop | Status |
| --- | --- |
| ASUS ROG G615JHR | Tested |
| Other laptops with Windows Dynamic Lighting | Experimental. For now the app looks for the G615JHR's lights, so expect only the on-screen view to work |

You need Windows 11, build 26100 or newer.

## How it works

**Preset, music or your own look** → a color for each light → **safety limiter** → Windows Dynamic Lighting → your lights

**Gentle on your lights.** Every color passes the safety limiter. It fades each change and allows at most 3
bright-dark-bright cycles a second per light, for imported presets too. Nothing is written to the lights' firmware.

**Private.** No account, no telemetry, no network connections. Music Vibe listens to what the laptop plays, never the
microphone, and saves no sound. A small log of when Windows gives or takes the lights stays in your Documents folder.

**Friendly to Armoury Crate.** AuraWave doesn't stop, change or replace it.

## Build it yourself

```powershell
powershell -ExecutionPolicy Bypass -File tools\setup-sdk.ps1          # once: .NET 10 SDK, this user only
powershell -ExecutionPolicy Bypass -File build.ps1                    # test and build
powershell -ExecutionPolicy Bypass -File packaging\register-app.ps1   # optional, needs Developer Mode
```

The app ends up in `%LOCALAPPDATA%\AuraWave\App`. Later, double-click `update.cmd` to build and
install the newest version. `tools\make-release.ps1` makes the portable zip, and
`tools\publish-app.ps1` builds a separate test copy while AuraWave is open.

| Folder | What it holds |
| --- | --- |
| `src/AuraWave.Core` | Safety limiter, effects, palettes, presets, sound analysis and a simulated laptop |
| `src/AuraWave.App` | The app (WinUI 3) |
| `src/AuraWave.Windows` | The real lights and the sound capture |
| `src/AuraWave.LightTest` | A small tool that lights one lamp at a time (`list`, `walk`, `hold`, `--simulate`) |
| `tests/AuraWave.Core.Tests` | Tests for the limiter, effects, profiles and music |

`AuraWave.App.exe --fake-lights` tries the app without touching any light; `--fake-lights=kept` also acts as if Windows
lets it keep the lights in the background.

---

AuraWave is an independent project, not affiliated with or endorsed by ASUS.
