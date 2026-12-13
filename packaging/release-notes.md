**XzoundWave Enhanced** is an independent, enhanced edition of [XzoundWave](https://github.com/X-zant/XzoundWave-Rivals-Sound-Toolkit) by Nikolas Becic, the Marvel Rivals sound modding toolkit. Every original feature is kept.

### Download

- **`XzoundWave-Enhanced-<version>-win-x64.exe`**: the whole app in one self-contained file. No .NET install needed. Put it anywhere and run it.
- **`XzoundWave-Enhanced-<version>-win-x64.zip`**: the same exe with LICENSE, THIRD-PARTY-NOTICES, README and a README-FIRST.

Windows 10/11 x64. The exe is not code-signed, so SmartScreen may warn on first run (More info › Run anyway). The audio decoder needs the [VC++ Redistributable x64](https://aka.ms/vs/17/release/vc_redist.x64.exe), which most machines already have.

### New in 1.3.0: more games, quieter look

- **Game switcher** at the top left. Marvel Rivals keeps its full workspace; switching away and back keeps it as it was.
- **Dispatch** (FMOD Studio banks), *Supported*: browse, preview, extract, replace, build, install with backups, restore. Rebuilt banks decode bit-exact and load in the game's own FMOD runtime; not yet played through in the game.
- **Civilization VI** (loose Wwise banks), *Experimental*: the same workflow; Vorbis, PCM and Wwise IMA ADPCM replacements. Not tested in the game.
- **Any folder** of unencrypted FMOD Studio banks or loose Wwise `.bnk`/`.wem`, *Experimental*, with a folder check that says what is and is not supported before you open it.
- **Restyled**: one neutral dark palette and one accent colour, flatter buttons, a static Setup marker instead of the pulse.
- Not supported and reported as such: encrypted FMOD banks, FMOD Ex, Wwise `.pck`, Unreal paks of games other than Marvel Rivals. Rebuilt FMOD banks are 16-bit PCM, so they are larger than the originals.

Details: [README › Other games](../blob/main/README.md#other-games).

### Getting started

1. Run `XzoundWave.exe` and open the **Setup** tab. The Paks folder is detected on Steam installs.
2. Paste the game's AES key (the same one FModel uses) and use **More › Fetch latest mappings**.
3. **Load game**, pick a hero/skin/.bnk, listen, drop `{MediaID}-note.wav` files on the window, and **Build mod**.

### Also in this edition (since 1.2.0), compared with XzoundWave 1.1.2

- **Search**: the filter box takes several words, `"quoted phrases"` and `-exclusions`, and searches categories. There is also a finder for the hero/skin/.bnk tree (Ctrl+Shift+F, Enter for the next match).
- **Playback feedback**: a *Game original* / *Mod's audio* / *Your replacement* now-playing label, hover tooltips on replaced rows, and keyboard shortcuts: Space to play, Shift+Space for the original, Esc to stop, F1 for the full list.
- **Staging**: play a staged file before building, jump to the sound it replaces, show it in its folder, and unstage it with Delete. Build mod now catches staged files that went missing and offers to build the rest.
- **Reliability**: settings and projects are saved atomically, and each project keeps a `.bak` of its previous save. A corrupt settings file is kept aside instead of being overwritten. Unexpected errors go to `%AppData%\XzoundWave\logs` instead of closing the window.
- **Feedback**: a busy bar shows while long work runs, and the status line keeps its last 60 messages (hover to read them, right-click to copy).
- **Packaging**: the Windows build is self-contained, and CI builds and tests every tag.

Full list: [IMPROVEMENTS.md](../blob/main/IMPROVEMENTS.md). Build from source: [docs/BUILDING.md](../blob/main/docs/BUILDING.md).

### Licence

The app is MIT licensed (c) Nikolas Becic, and this edition's changes are MIT as well. The executable also includes UAssetToolRivals (GPL-3.0); see THIRD-PARTY-NOTICES.md. The complete source is in this repository. Marvel Rivals and its audio belong to NetEase and Marvel; nothing of the game is included.
