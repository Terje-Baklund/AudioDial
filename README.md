# AudioDial

AudioDial lets you control Windows audio with a Behringer X-Touch Mini. Assign apps or the master output to the eight dials, mute groups, control a recording device with the fader, and run actions from the lower button row.

![AudioDial interface preview](Assets/readme-control-surface.svg)

## Contents

- [Download](#download)
- [Quick start](#quick-start)
- [Controls](#controls)
- [Build](#build)
- [Troubleshooting](#troubleshooting)

## Download

Download the [AudioDial 1.0.9 Windows x64 setup](https://github.com/Terje-Baklund/AudioDial/releases/download/v1.0.9/AudioDial-Setup-1.0.9.exe) from [GitHub Releases](https://github.com/Terje-Baklund/AudioDial/releases/latest). Setup includes the .NET runtime and adds a Start menu shortcut. A desktop shortcut and sign-in startup are optional. Exit AudioDial from its tray menu before updating. Uninstalling keeps settings in `%LOCALAPPDATA%\AudioDial`.

## Quick start

1. Install and open AudioDial.
2. Choose the X-Touch Mini MIDI input and output in the MIDI menu. The output drives the controller lights.
3. Add apps, **Master output**, or **Focused program** to a dial. A dial can control multiple targets.
4. Turn an encoder or use the on-screen slider to adjust volume. Press an encoder while another app is focused to assign it.
5. Click an action button below a dial to configure a media command, application, file, PowerShell script, or custom command.

## Controls

- **Encoder turn:** adjust the assigned audio level on a logarithmic scale. **Dial step** sets the change per tick.
- **Encoder press:** add the focused application to that dial.
- **Upper button row:** mute or unmute the matching dial group.
- **Lower button row:** run the action configured for that button.
- **Fader** controls assigned apps, the master output, or a recording device. In Mackie Control mode, **A** brings the running AudioDial window to the foreground and **B** toggles fader mute.
- **Popup:** briefly shows the channel, level, and mute state. Its corner can be changed with **Popup position**.

Closing the window hides AudioDial in the notification area so MIDI controls keep working. Reopen it from the tray icon. Choose **Exit AudioDial** in the tray menu to quit. Use the **Startup** control to launch it when you sign in.

## Build

Install the .NET 8 SDK or newer with Windows Desktop support, then run:

```powershell
dotnet build -c Release
dotnet run -c Release
```

To build the self-contained x64 installer, install Inno Setup 6 and run `.\Build-Installer.ps1`. To publish a standalone executable instead, run `.\Publish-Standalone.ps1`.

## Troubleshooting

- AudioDial reconnects to devices and apps as they start. If a dial says **Waiting for audio**, start playback in the assigned app. **Focus** follows the last active app outside AudioDial.
- If MIDI messages arrive but the controller lights stay off, select the matching MIDI output and run **Test controller lights** from the MIDI menu.
- If an encoder does not adjust volume, check its MIDI input and mapping in the gear menu.
