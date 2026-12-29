# FluxPlayer 1.5.0

### Highlights

- **Playback stays usable when a file fails.** The reason appears under the title and the list continues with the next item.
- **Settings that were stored without effect now apply.** Video output, scaler, subtitle encoding, folders, large text, spoken messages and update checks work as labeled.
- **Keyboard and contrast.** Tab reaches every main-window button, and high contrast sits under Appearance.
- **Steadier video.** Stopping or switching a video with subtitles no longer freezes the window, and subtitles no longer flicker under load.

### Added

- When a playlist file fails, the reason appears in red under the title and playback continues with the next item. If none remain playable, the list stops.
- High contrast is under Settings → General → Appearance, separate from the themes, and works over the light or dark theme.
- Tab reaches every button in the main window. Space, Enter and the arrow keys act on the focused button.
- Tool windows can shrink to 480 px in height; content that does not fit scrolls.
- Settings that were saved without effect now apply: video output and scaler, fullscreen cursor lock, subtitle encoding, playlist and recording folders, the temporary folder, large interface text, spoken on-screen messages and subtitles, speech speed and volume, and update checks. Check now on the About page reports a newer GitHub release and never downloads or installs it.

### Screenshots

<img src="../../screenshots/en/mica-dark.png" width="1100" alt="Dark Mica with the active player">

<img src="../../screenshots/en/mica-light.png" width="1100" alt="Light Mica">

<img src="../../screenshots/en/music.png" width="1100" alt="Music workspace and playlist">

<img src="../../screenshots/en/equalizer.png" width="800" alt="Graphic equalizer">

### Changed

- About 635 phrases that were still in English now appear in Spanish.
- The project page and 1.4.0 notes now have matching English and Spanish coverage, with screenshots of all four themes.
- The GitHub and Microsoft Store publication guide is in `docs/GITHUB-RELEASE.md`.

### Fixed

- Stopping or switching a video with subtitles just after it opens no longer freezes the window for several seconds.
- Subtitles no longer flicker when the computer is under load.
- The player follows the latest command when pausing while a file opens, removing playlist rows, or interrupting an A–B repeat.
- Closing a window that is still opening no longer raises an error.
- The equalizer Reset button fits in Spanish, and the mini player is readable in the light theme.

**Installer signature.** Unsigned / Sin firma. Verify the file with `SHA256SUMS.txt`.
