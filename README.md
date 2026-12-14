# JblTray

[![build](https://github.com/mahmutorhan/JblTray/actions/workflows/build.yml/badge.svg)](https://github.com/mahmutorhan/JblTray/actions/workflows/build.yml) [![release](https://img.shields.io/github/v/release/mahmutorhan/JblTray)](https://github.com/mahmutorhan/JblTray/releases/latest)

Battery, noise control and audio output for the **JBL Tune 680NC** headphones, from the Windows tray.

[Türkçe](README.tr.md)

<p align="center">
  <img src="docs/images/panel-dark.png" width="300" alt="The panel in the dark theme">
  &nbsp;&nbsp;
  <img src="docs/images/panel-light.png" width="300" alt="The panel in the light theme">
</p>

<p align="center">
  <img src="docs/images/settings.png" width="380" alt="The settings window">
  &nbsp;&nbsp;
  <img src="docs/images/log.png" width="380" alt="The log window">
</p>

## What it does

- **Noise control:** Noise Cancelling, Ambient Aware, TalkThru and Off, the same modes the JBL Headphones phone app offers.
- **Battery:** percentage in the panel, a battery gauge in the tray icon, a warning below 15%.
- **Connect / disconnect** the headphones and **turn Bluetooth on or off** from the panel.
- **Audio output:** switch between the headphones and your speakers with one click; the ▾ arrow lists every output. A volume slider with mute.
- **Connected card:** a small card at the bottom of the screen when the headphones connect. It never takes focus.
- **Tray icon:** a battery like the Windows one, filled to the level (green, orange, red); the tooltip shows the percentage. Optionally the mode instead.
- **Light, dark or automatic** theme, **English and Turkish**, start with Windows.
- **Log window** that shows every message exchanged with the headphones.

## Status

A personal project, tested on one setup:

| | |
|---|---|
| Headphones | JBL Tune 680NC |
| PC | Windows 11 |

Other JBL models may use the same protocol but have not been tried. The app looks for a paired Bluetooth device whose name contains "JBL".

## Install

1. Pair the headphones in Windows Bluetooth settings.
2. Download `JblTray.exe` from the [latest release](https://github.com/mahmutorhan/JblTray/releases/latest) and run it. It is a single file and needs no .NET installation.
3. The file is not code-signed, so Windows may warn you the first time ("Windows protected your PC"): choose **More info**, then **Run anyway**.

To remove it: turn off "Start with Windows" in Settings, exit the app, delete the exe, `%LOCALAPPDATA%\JblTray` and the registry key `HKCU\Software\JblTray`.

## Using it

| Where | What |
|---|---|
| Left-click the tray icon | The panel: battery, mode selector, audio output, volume, Bluetooth on/off, connect/disconnect, settings |
| Right-click the tray icon | The same options as a standard menu |
| Panel → Settings | Theme, language, tray icon style, start with Windows, Bluetooth settings, log |

## How it works

The headphones expose a vendor BLE GATT service. The app talks to it the same way the official phone app does; the messages were worked out from Android Bluetooth HCI snoop logs and from what the headphones answered. See [docs/PROTOCOL.md](docs/PROTOCOL.md).

- The control channel is opened **only when needed** (changing a mode, reading the state) and closed after 10 seconds of inactivity, so Windows can disconnect the headphones normally.
- Every message sent to the headphones passes an allow-list (`JblProtocol.MaySend`): only reading the three noise-control switches and setting one of them to on/off is allowed. Nothing else (firmware, reset, pairing…) can be sent.
- Connect / disconnect uses Windows' own Bluetooth audio driver request (`KSPROPERTY_ONESHOT_RECONNECT` / `DISCONNECT`), documented by Microsoft.
- The default audio output is switched with Windows' `IPolicyConfig` interface; volume uses [NAudio](https://github.com/naudio/NAudio).

## Known limits

- When the panel is closed, a mode change made with the headphone button shows up in the tray icon within about a minute (the channel is not kept open).
- Within 10 seconds after the panel closes, disconnecting from Windows settings may fail because the channel is still open. The panel's own **Disconnect** button always works.
- Switching to **Off** from Ambient Aware or TalkThru may briefly pass through Noise Cancelling; the headphones only accept turning ANC off.

## Build

Requires the .NET 8 SDK (or Visual Studio 2022 with ".NET desktop development").

```powershell
dotnet build
dotnet publish -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o publish
```

Optional: put a square, transparent `Assets\kulaklik.png` before building and it is embedded as the headphone picture; otherwise a simple drawing is used. Translations are in `Lang\*.json`; a `Lang\xx.json` next to the exe overrides the embedded one.

Every push builds the app on GitHub Actions; pushing a tag like `v1.0.0` publishes a release with the exe.

## Privacy

No network code. The log is a local text file, `%LOCALAPPDATA%\JblTray\jbltray.log`. Settings are stored under `HKCU\Software\JblTray`.

## Disclaimer

JBL and Harman are trademarks of their owners. This project is not affiliated with or endorsed by JBL or Harman. It talks to your headphones in ways the manufacturer does not support; use it at your own risk.

## License

[MIT](LICENSE) © 2026 Mahmut Orhan
