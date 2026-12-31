<p align="center">
  <img src="docs/banner.png" alt="AuraWave: your laptop lights, your way" width="100%">
</p>

<p align="center">
  <b>Make your ROG laptop's keyboard and light bar flow, glow and dance to your music.</b><br>
  A free Windows app with a live preview, so you see every look before your lights do.
</p>

<p align="center">
  <a href="https://github.com/TarunSagaram/AuraWave/releases/latest"><img src="docs/download.png" alt="Download AuraWave for Windows" width="260"></a>
</p>

<p align="center">
  <a href="#quick-start">Quick start</a> ·
  <a href="#keep-your-lights-in-the-background">Background setup</a> ·
  <a href="#questions-and-fixes">Questions and fixes</a> ·
  <a href="#build-it-yourself">Build it yourself</a>
</p>

<p align="center">
  <img src="docs/demo.webp" alt="AuraWave moving through presets, following music and making a new look" width="860">
</p>

## Take a look

### Pick a preset

12 animated looks, from Aurora to Neon Tokyo. Recolor any of them with **48 palettes**, then set the speed, brightness
and softness.

<img src="docs/presets.webp" alt="The preset gallery under a live view of the laptop" width="860">

### Turn on Music Vibe

Play anything on your laptop and the lights follow. Quiet parts go dark, build-ups rise and drops flood the whole laptop.

<img src="docs/music-vibe.webp" alt="Music Vibe with eight styles, an intensity choice and a sound visualizer" width="860">

| Style | What it does |
| --- | --- |
| **Immersive** | Bass rolls from the keys out to the light bar, voices drift, drums sparkle |
| **Fireworks** | Every drum bursts somewhere else on a dark sky |
| **Orbit** | Two lights chase each other round your laptop |
| **Rise** | Light floods up from the front as the song gets fuller |
| **Spectrum** | Low to high notes across the keys, bass around the edge |
| **Bass Pulse** | The whole laptop throbs, with a new color on every beat |
| **Flow** | Streams of color that speed up with the music |
| **Stereo** | Left and right speakers light their own side |

Choose **Chill**, **Vibe** or **Party** for how strongly the lights react. **Auto mix** changes palettes during a song,
and **Album art** takes its colors from the cover, if your music player shares it with Windows.

### Create your own

Pick an effect, pick colors, pick where. Or press **Surprise me**.

<img src="docs/create.webp" alt="The Create screen with three steps: effect, colors and where" width="860">

<details>
<summary>More about Create, saving and sharing</summary>

- Light everything, the keyboard, the light bar, one side, or single lights you click on the laptop.
- Switch on **Advanced** to stack up to 16 layers, each with its own lights, colors and effect.
- Undo and redo work throughout.
- Your looks, music setups and palettes appear under **My presets**. They are stored in
  `Documents\AuraWave\My presets`, and you can export them as small `.aurawave` files to share.

</details>

## Quick start

**You need** Windows 11 version 24H2 (build 26100) or newer. AuraWave is tested on the ASUS ROG G615JHR; see
[other laptops](#questions-and-fixes).

1. **Download** the `win-x64.zip` file from the [latest release](https://github.com/TarunSagaram/AuraWave/releases/latest).
2. **Unzip** it into a folder you will keep, such as `Documents`.
3. **Open** `AuraWave.App.exe` in the unzipped `AuraWave` folder.
4. **Turn on** the **Control my lights** switch at the top right.

Until you turn that switch on, AuraWave only draws on the screen and leaves your real lights alone.

> [!NOTE]
> **Windows may warn you the first time.** AuraWave isn't signed, because a signing certificate costs money, so Windows
> can't tell who made it. If you see "Windows protected your PC" and you trust this project, choose
> **More info > Run anyway**. If Smart App Control is on, Windows may block the app completely. You don't need to turn
> that protection off: you can leave the app, or read the code first. Each release lists the zip's SHA-256, so you can
> check that your download is the same file.

## Keep your lights in the background

After the quick start, AuraWave has your lights only while its window is in front. This optional setup lets it keep them
while you play or work.

**Why Developer Mode?** Windows gives background lighting only to apps it knows as installed packages, and it accepts
an unsigned package like this one only in Developer Mode. That mode allows other unsigned packages too, so turn it on
only if you're comfortable with that.

1. If AuraWave is open, right-click its icon next to the clock and choose **Quit**.
2. In Windows Settings, search for "developer" and turn on **Developer Mode**.
3. Open the unzipped `AuraWave` folder, click the address bar, type `powershell` and press Enter.
4. Run this:

   ```powershell
   powershell -ExecutionPolicy Bypass -File register-app.ps1
   ```

5. Open **AuraWave** from the Start menu and turn on **Control my lights**.
6. In **Settings > Personalization > Dynamic Lighting > Background light control**, drag AuraWave to the top.

When you close the window, choose **Keep running**. AuraWave stays next to the clock.

<details>
<summary>Updating or removing AuraWave</summary>

**Update:** quit AuraWave, unzip the new version into a new folder, and run `register-app.ps1` there if you use the
background setup. Your looks are kept, because they are in your Documents folder.

**Remove:** quit AuraWave, run the line below if you did the background setup, then delete the unzipped folder. You can
turn Developer Mode off again too.

```powershell
Get-AppxPackage AuraWave.App | Remove-AppxPackage
```

</details>

## Questions and fixes

<details>
<summary><b>My lights don't change</b></summary>

- Check that **Control my lights** is on. The label at the top left should say "Controlling your lights".
- If it says Windows isn't giving AuraWave the lights, open **Settings > Personalization > Dynamic Lighting** and check
  that Dynamic Lighting is on for your laptop.
- If it says your lights weren't found, turn the switch off and on. If that doesn't help, your laptop may not be
  supported yet.

</details>

<details>
<summary><b>Armoury Crate takes the lights back</b></summary>

Windows decides which app has the lights. Without the [background setup](#keep-your-lights-in-the-background), another
app gets them as soon as you leave AuraWave's window. With it, make sure AuraWave is at the top of **Background light
control** and that you opened it from the Start menu.

You don't need to uninstall Armoury Crate. AuraWave doesn't stop, change or replace it, and quitting AuraWave gives the
lights back.

</details>

<details>
<summary><b>Does it work on other laptops?</b></summary>

| Laptop | Status |
| --- | --- |
| ASUS ROG G615JHR | Tested |
| Other laptops with Windows Dynamic Lighting | Experimental, not tested |

AuraWave looks for the G615JHR's light controller. On another laptop it may not find the lights, or the laptop on
screen may not match yours. The preview works either way. If you try one, please
[open an issue](https://github.com/TarunSagaram/AuraWave/issues) and say what happened.

</details>

<details>
<summary><b>Music Vibe doesn't react</b></summary>

Check that sound is playing through this laptop. If an app uses the speakers on its own, AuraWave can't hear it. For
quiet music, raise **Sensitivity**.

</details>

## Gentle on your lights, private by design

- **No harsh flashing.** Every color goes through a safety limiter that fades changes and allows at most 3
  bright-dark-bright cycles a second per light, even in Party and in looks you import.
- **Nothing permanent.** AuraWave uses Windows Dynamic Lighting and never writes to the lights' firmware.
- **Nothing leaves your PC.** There is no account and no tracking, and the app doesn't use the internet.
- **No microphone.** Music Vibe listens to what the laptop plays, and saves no sound. Album covers are only looked at
  on your PC. A small log of when Windows gives or takes the lights stays in your Documents folder.

## Build it yourself

<details>
<summary>Commands and project layout</summary>

Run these in the project folder. The first one downloads the .NET 10 SDK for your user only.

```powershell
powershell -ExecutionPolicy Bypass -File tools\setup-sdk.ps1          # once
powershell -ExecutionPolicy Bypass -File build.ps1                    # test and build
powershell -ExecutionPolicy Bypass -File packaging\register-app.ps1   # optional, needs Developer Mode
```

The app ends up in `%LOCALAPPDATA%\AuraWave\App`. Later, double-click `update.cmd` to build and install the newest
version. `tools\make-release.ps1` makes the portable zip.

To try the app without touching any light, run `AuraWave.App.exe --fake-lights`.

| Folder | What it holds |
| --- | --- |
| `src/AuraWave.Core` | Safety limiter, effects, palettes, presets, sound analysis and a simulated laptop |
| `src/AuraWave.App` | The app (WinUI 3) |
| `src/AuraWave.Windows` | The real lights, the sound capture and the album colors |
| `src/AuraWave.LightTest` | A small tool that lights one lamp at a time |
| `tests/AuraWave.Core.Tests` | Tests for the limiter, effects, saved looks and music |

</details>

---

AuraWave is an independent project, not affiliated with or endorsed by ASUS.
