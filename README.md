# Needle

A small, lightweight Apple Music player for Windows.

Needle is a 1.5 MB app that opens Apple's own web player ([music.apple.com](https://music.apple.com)) in its own window, using the Edge WebView2 engine that Windows already ships with. You don't need the full Apple Music app or a browser tab left open.

> **Unofficial.** Needle is not made by, affiliated with, or endorsed by Apple. Apple Music is a trademark of Apple Inc. You need your own Apple Music subscription.

## Features

- **Tray player.** Minimising hides the window to the tray and the music keeps playing.
- **Tray menu:** Play/Pause, Next, Previous, Show window, Reload, Quit.
- **Media keys** work while the window is hidden.
- **Keep playing when closed** (optional). With this off, the X button quits.
- **Low-memory mode** (on by default). On one test PC it used about 165–210 MB of RAM and under 1% CPU while hidden in the tray.
- Follows the Windows dark or light theme.
- Runs one copy at a time. Opening it again brings back the running window.

## What it doesn't do

- **No DRM workarounds.** Songs play only through the browser engine's licensed protection module, the same as in Edge.
- **No offline playback.** The web player can't download songs.

## Requirements

- Windows 10 or 11 (64-bit)
- [.NET 8 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/8.0)
- Microsoft Edge WebView2 Runtime (already on Windows 11)

## Build

```powershell
dotnet publish -c Release -o dist
```

This puts the app at `dist\Needle.exe`. Your sign-in and cache are stored in `%LOCALAPPDATA%\Needle`.

`make-icon.ps1` draws `needle.ico`.

## Troubleshooting

```powershell
.\dist\Needle.exe --diag diag.txt
```

This loads the player, writes what it found (engine version, page, DRM module, and a screenshot) to `diag.txt`, then exits.

## License

[MIT](LICENSE)
