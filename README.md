<p align="center">
  <img src="site/img/logo.png" width="560" alt="SHATTERDAY">
</p>

<p align="center"><b>A grumpy asteroid is drifting toward Hollyhock on festival morning. Grab a shovel, little digger. You have 90 days.</b></p>

<p align="center">
  <a href="https://nearbycoder.github.io/shatterday/">Website</a> ·
  <a href="https://nearbycoder.github.io/shatterday/play/">Play in your browser</a> ·
  <a href="https://github.com/nearbycoder/shatterday/releases/latest">Download</a> ·
  <a href="docs/GDD.md">Game design</a> ·
  <a href="docs/iterations">Dev log</a>
</p>

SHATTERDAY is a free, open-source, third-person asteroid-digging game in a chunky toon low-poly style. Each day, Pip the bunny rides the Teacup down to the Big Grumble. Pip digs until the air runs low, bungees home with a pouch full of ore, sells it to Mossby, and upgrades:

- **Tools:** six of them, from the Pebble Pick to the Bumblebee Swarm.
- **Upgrades:** 36 of them.
- **Garden Deck cannons:** nine veggie cannons.
- **Buddies:** little helpers.

Shatter the whole rock before Shatterday, and the festival is saved.

Along the way:

- **Shift events:** Pebble Showers, Sun Sneezes (get into the shade!) and a satellite falling out of the sky.
- **Curios:** 37 hidden curios in seven sets. Each completed set gives a permanent bonus.
- **Tips:** a gentle coach for your first days, and Grandma Clover's advice when you're about to miss a tool.
- **Endings:** a proper ending, then **New Game+**. Keep your curios, and face a grumpier Grumble.
- **Difficulties:** Cozy, Classic and Tough. Settings for text size, flashing, tap-to-mine, aim assist, camera shake, tips and Low/Medium/High graphics.

![Pip mining on the Big Grumble](site/img/shots/mining.jpg)

## Play

[Play it in your browser](https://nearbycoder.github.io/shatterday/play/) (about a 30 MB download; a computer with Chrome, Edge, Firefox or Safari 16.4+ is best), or grab a build from the [latest release](https://github.com/nearbycoder/shatterday/releases/latest):

| Platform | File | Notes |
|---|---|---|
| Windows 10/11 x64 | `Shatterday-Windows-x64.zip` | Unzip and run `Shatterday.exe`. It isn't code-signed, so SmartScreen may ask: choose *More info → Run anyway*. |
| macOS 12+ (Apple Silicon & Intel) | `Shatterday-macOS.zip` | It isn't notarized, so right-click → *Open* the first time. |
| Linux x86-64 | `Shatterday-Linux-x64.tar.gz` | Extract and run `./Shatterday.x86_64`. |
| Android 8+ (ARM64) | `Shatterday-Android.apk` | Sideload. Touch controls are built in. |
| iOS 15+ | `Shatterday-iOS-Xcode.zip` | An Xcode project. Sign it with your own Apple ID and run it on your device. |

**Controls (keyboard and mouse):**

| Action | Key |
|---|---|
| Move | WASD |
| Jump / jetpack | Space (hold for jetpack) |
| Mine | Left mouse |
| Bungee home | Hold R |
| Board the Teacup | E |
| Scan for ore | C |
| Popper | G |
| Cycle poppers | V |
| Pause | Esc |

Gamepad and touch are supported too.

## Build from source

You need **Unity 6000.6.2f1** with the Windows, Mac, Linux, Android and iOS build modules for the platforms you want.

```bash
git clone https://github.com/nearbycoder/shatterday && cd shatterday
# open ./Shatterday in the Unity Hub, or build headless:
tools/unity-batch.sh -executeMethod Shatterday.EditorTools.CI.SetupAndBuildLinux
tools/unity-batch.sh -buildTarget Win64 -executeMethod Shatterday.EditorTools.CI.BuildWindows
tools/unity-batch.sh -buildTarget OSXUniversal -executeMethod Shatterday.EditorTools.CI.BuildMac
tools/unity-batch.sh -buildTarget Android -executeMethod Shatterday.EditorTools.CI.BuildAndroid
tools/unity-batch.sh -buildTarget iOS -executeMethod Shatterday.EditorTools.CI.BuildIOS
tools/package-release.sh            # → builds/release/*, named like the site's download buttons
tools/build-web.sh                  # → builds/web, the browser version (needs the Web build module)
tools/publish-site.sh --play        # puts site/ and builds/web on GitHub Pages
```

- **Scene:** the whole scene (camera, lights, UI, world) is built in code by `Shatterday.EditorTools.CI.Setup`, so there is nothing to wire up by hand in the editor.
- **Logs:** go to `builds/logs/`.

### The browser version

It is the whole game, with WebGL 2 and one thread, on a host that can't send special headers (GitHub Pages).

- **Page:** `Shatterday/Assets/WebGLTemplates/Shatterday`. `shell/shell.js` unpacks the gzipped build, shows the loading screen, keeps saves in IndexedDB, and streams the music and voices, so the first visit downloads about 30 MB. `Scripts/Core/Web.cs` is the game's end of it.
- **One thread:** `VoxelWorld` rebuilds dug chunks in turn, within a budget each frame. Run a desktop build with `-voxels-oneatatime` to try that path there.
- **Slow computers:** with Graphics on Auto, `Scripts/Game/WebPace.cs` lowers the picture when frames run long.
- **Tests:** `tools/playtest/web` plays it in real browsers: `bot.mjs` for whole days and frame times, `act.mjs` for clicks, keys, touch and a pretend controller.

### Test bots

- **Smoke tour:** `./builds/linux/Shatterday.x86_64 -batchmode -logFile $PWD/smoke.log -shatterday-smoke $PWD/smoke`.
  - Plays several shifts headless and saves screenshots: the title, hub, shops, mining, scanning, poppers, every shift event, a curio pickup and the cabinet.
  - Use absolute paths.
- **Economy bot:** `tools/unity-batch.sh -executeMethod Shatterday.EditorTools.SimCI.Run`.
  - Plays all 90 days at several skill levels.
  - Reports when each tool, upgrade and cannon is bought, and whether the Grumble gets shattered in time.

## Project layout

| Path | What lives there |
|---|---|
| `Shatterday/Assets/Shatterday/Scripts/Core` | Save state, game data, economy (`GameSession`), achievements, curios |
| `…/Scripts/Voxel` | 160³ voxel asteroid, surface-nets mesher (Burst jobs), materials |
| `…/Scripts/Game` | Shift flow, automation (cannons and buddies), poppers, events, world curios, scanner |
| `…/Scripts/Player` | Radial-gravity character controller, camera, mining tool, input |
| `…/Scripts/Visual` | Toon materials, FX, the hub diorama, the Grumble's face, deck guns |
| `…/Scripts/UI` | UI Toolkit screens built in code (`Resources/UI/shatterday.uss`) |
| `…/Scripts/Testing` | Smoke runner and economy simulator |
| `art/models/src` | Model sources and the build pipeline (see below) |
| `tools/audio` | ElevenLabs generation scripts and the audio manifest pipeline |
| `site/` | The GitHub Pages marketing site. `tools/publish-site.sh` publishes it to the `gh-pages` branch |
| `docs/` | Game design doc and per-iteration dev log |

## How the assets were made

- **3D models:**
  - Written as code in [Sculta](https://github.com/wrong-nebula/sculta) (`.sculta` scripts).
  - Repaired, decimated, UV-packed and given collision hulls by [Hullyeah](https://github.com/wrong-nebula/hullyeah).
  - Rigged and animated with [BoneDry](https://github.com/wrong-nebula/bonedry).
  - Rebuild them with `python3 art/models/src/props/build.py` (props) and the character build scripts in `art/models/src/characters`.
- **Concept art, logo and icon:** generated with Google Gemini, then used as the reference for the models (`art/concept`).
- **Music, voices and sound effects:** generated with ElevenLabs (`tools/audio`). To regenerate them, set `ELEVENLABS_API_KEY` and run `python3 tools/audio/gen.py`, then `python3 tools/audio/process.py`. The key is read from the environment and never written to disk.

## Contributing

Bug reports, balance ideas, translations and pull requests are all welcome. The [dev log](docs/iterations) explains why things are the way they are.

## License

The source code is released under the [MIT License](LICENSE). The art, models and audio in this repository are provided for use with this project and its forks.
