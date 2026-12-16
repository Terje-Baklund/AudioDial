# AudioDial

AudioDial is a Windows 11 mixer for the Behringer X-Touch Mini. The control surface mirrors the eight encoders, two button rows, and fader. Each dial can control several applications and the selected master output together.

![AudioDial control surface preview](Assets/readme-control-surface.svg)

## Download and install

Download [AudioDial Setup 1.0.8 for Windows (x64)](https://github.com/Terje-Baklund/AudioDial/releases/latest/download/AudioDial-Setup-1.0.8.exe) from the [latest GitHub release](https://github.com/Terje-Baklund/AudioDial/releases). Setup installs AudioDial for the current user under `%LOCALAPPDATA%\Programs\AudioDial`, creates a Start menu shortcut, and adds an entry in Windows Installed apps. A desktop shortcut and sign-in startup are optional. Exit AudioDial from its tray menu before installing or updating. Uninstalling leaves the settings in `%LOCALAPPDATA%\AudioDial` intact.

To rebuild the installer, install Inno Setup 6 and run `.\Build-Installer.ps1` from the project folder. The script publishes the self-contained x64 application and compiles the setup executable.

## Using the mixer

1. Start AudioDial and choose the X-Touch Mini from the MIDI button. The app opens the matching MIDI output for the lights. Use **Choose MIDI output** if Windows exposes it under another name.
2. Select **Add target** on a dial. Search for an app, choose **Master output**, choose an **Input** device, or choose **Focused program** to follow the last foreground program outside AudioDial. Repeat to add more tags. Select a tag to remove it.
3. Move the channel slider or turn its encoder to set the volume for every assigned app. The slider uses a logarithmic curve from −60 dB to 0 dB. Use **Dial step** to set the decibels per encoder tick in Mackie Control mode. The setting applies to all dials. Zero selects the minimum level. **Mute group** toggles the whole group.
4. Press an encoder while another app is focused to add that app to its channel. The upper button row mutes the corresponding groups. The lower row runs the configured actions.
5. Click an action button in the on-screen surface to configure it. Choose a media command, an application, a file, a PowerShell script, or a custom command. Application search includes Start menu shortcuts and running apps. Browse for a file or enter a command when it is absent. Select **Save** to keep the assignment. The corresponding X-Touch lower-row button runs it.
6. In Mackie Control mode, the controller's **A** button opens the running AudioDial window and **B** mutes or unmutes the fader targets. Select **Fader targets** to assign apps, the master output, or recording devices such as a microphone. The initial configuration assigns the master output.

For an executable, choose **Run application** and browse to its `.exe`. A full path starts the program in its own folder. Arguments are optional and can be entered separately. Launch errors appear in the popup and status line. X-Touch Mini action buttons use their physical left-to-right positions automatically. Older learned action mappings are ignored while the X-Touch Mini is connected.

**Open file** also accepts executable arguments. Enter a full command such as `C:\Windows\System32\control.exe mmsys.cpl`, or put the executable path in the file field and `mmsys.cpl` in **Arguments (optional)**. Quote paths containing spaces when entering a full command.

To type PowerShell directly, choose **PowerShell command or script**, enter the code in the multiline editor, and select **Save**. The action runs in Windows PowerShell when the assigned controller button is pressed. For example, `Start-Process mmsys.cpl` opens the Windows Sound control panel. Choose **Run PowerShell script file** for an existing `.ps1` file.

Older settings are converted to one setup. Existing A assignments take priority, with B assignments filling empty slots. The original settings are backed up to `settings.before-single-setup.json` in the AudioDial settings folder when the converted settings are first saved.

Right-click the on-screen **B · Fader mute** button to open its target picker. When the fader has no targets, clicking B opens the picker too. Input assignments change the Windows recording device's volume and mute state.

Volume changes and mute toggles show a brief popup. It displays the channel, assigned programs, level, and mute state. The popup sizes itself to its content and defaults to the top left. Use **Popup position** to choose another corner. The popup does not take keyboard focus. Orange indicates audio on and grey indicates muted.

Select **Startup · Off** to run AudioDial when you sign in to Windows. Select **Startup · On** to remove the registration. The setting uses the current user's Windows Run entry and does not require administrator access. Enable it from the executable's permanent location so the registered path remains valid.

Closing the main window hides it to the notification area. MIDI and audio controls continue running. Open AudioDial from its tray icon, or launch the executable again to bring the existing window forward. Right-click the tray icon and select **Exit AudioDial** to stop the application completely. Windows may place the icon under **Show hidden icons**.

The output selector chooses which device the master tag controls. Application controls cover sessions on all active outputs. An app appears in the picker when it has a window or a Windows audio session. If it has no session yet, start playback in the app. Windows creates the session when the app opens an audio stream.

## Controller modes and lights

![X-Touch Mini control map](Assets/readme-controller-map.svg)

The mode button offers Auto, Standard MIDI, and Mackie Control. Auto detects the mode after an input message. Selecting Standard MIDI or Mackie Control also sends the X-Touch Mini a mode selection message. The controller can also be switched by holding its MC button while reconnecting USB.

Mackie Control uses relative encoder turns and supports the A-open and B-mute controls. Pressing A shows the existing window while AudioDial is running in the notification area. It cannot start a stopped application. Standard MIDI uses the controller's built-in A/B presets, so use the tray icon and on-screen fader mute in Standard mode. The rings show the channel volume, the upper buttons indicate muted groups, and the lower buttons indicate configured actions. Empty channels and unconfigured actions have their lights off.

The MIDI button includes **Test controller lights**. Select the controller mode first, then run the test. The bottom of the window shows the last incoming MIDI message and the selected LED output. If no message appears when turning a knob, check the input selection and close other software using the controller. If messages appear but lights stay dark, select the matching output and run the light test.

The gear on each dial opens MIDI mapping. Choose **Adjust volume**, **Assign focused app**, or **Toggle mute** to teach that function a controller message. The selected row waits for a turn or press and then displays the learned message. The default mappings already support the X-Touch Mini. Use **Restore dial defaults** to remove the custom mappings for that dial.

Use **Learn MIDI button** in the action editor for a custom action key. The MIDI menu can reset mappings. The status line reports incoming messages per second while the controller is moving. Continuous MIDI updates are combined for the interface, while button events retain their order.

Assignments use process names so they survive app restarts. Apps with the same process name share an assignment. Older assignments stored as process IDs must be added again. Settings are saved in `%LOCALAPPDATA%\AudioDial\settings.json`.

## Build and run

Install the .NET 8 SDK or a newer SDK with Windows Desktop support, then run

```powershell
dotnet build -c Release
dotnet run -c Release
```

The release executable is under `bin\Release\net8.0-windows\AudioDial.exe`.

## Create a standalone executable

From PowerShell in the project folder, run

```powershell
.\Publish-Standalone.ps1
```

The self-contained executable is copied to `AudioDial.exe` in the project folder. If that file is in use, the script saves a timestamped `AudioDial-Updated-*.exe` instead and prints its path. The x64 publish output is also available in `publish\win-x64\AudioDial.exe`. It includes the .NET runtime. The first publish may download the runtime packs. For Windows on ARM, run `.\Publish-Standalone.ps1 -Runtime win-arm64`.

## Diagnostics

The following commands write a report to the specified path. The audio diagnostic plays a silent wave and checks volume and mute toggling on its own session, then restores the original state.

```powershell
dotnet .\bin\Release\net8.0-windows\AudioDial.dll --diagnostics .\audio-report.txt
dotnet .\bin\Release\net8.0-windows\AudioDial.dll --ui-check .\ui-report.txt
dotnet .\bin\Release\net8.0-windows\AudioDial.dll --tray-check .\ui-report.txt
dotnet .\bin\Release\net8.0-windows\AudioDial.dll --midi-check .\midi-report.txt
```

The MIDI diagnostic briefly sends Mackie Control ring messages and then turns the rings off. It reports whether Windows accepted the output messages and counts incoming messages during the check.
