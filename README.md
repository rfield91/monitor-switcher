# Monitor Switcher

A small Windows 11 tray app for switching between groups of monitors, such as a work desk and a sim rig.

[![Download the latest release](https://img.shields.io/github/v/release/rfield91/monitor-switcher?style=for-the-badge&label=Download&color=0078D7)](https://github.com/rfield91/monitor-switcher/releases/latest/download/MonitorSwitcher.exe)

It is a single portable `.exe` with no installer. It uses the .NET Framework that comes with Windows 11, so there is nothing else to download.

## Using it

1. Run `MonitorSwitcher.exe`. All your monitors are listed, including ones that are connected but off.
2. Click **Identify** to show each monitor's number on its screen. **Identify off monitors** briefly turns on the others to show theirs. Use **Rename** to tell identical models apart.
3. Click **New group**. It starts with the monitors that are on now. Name it, tick the monitors you want, and pick the primary.
4. Switch by right-clicking the tray icon and choosing a group. Changes are saved as you make them.

Closing or minimizing the window collapses it to the tray. To quit, right-click the icon and choose **Exit**.

### Default group

Choose a default group and tick **Switch back to it after** to return to it when the PC hasn't been used for a while. A 15-second countdown appears first; any activity cancels it.

- Keyboard, mouse, game controllers and wheels all count as activity.
- By default it stays put while a full-screen app is running. If you often walk away with a game still open and want it to switch anyway, turn that off.
- It can also stay put while any app is keeping the screen awake. That is off by default because background apps can do this all day, which would stop it ever switching.
- It can't switch while Windows is locked, so use a shorter time than your lock timeout.

### Shortcuts and scripts

```
MonitorSwitcher.exe --switch "Sim"    switch to a group and exit (exit code 1 if it fails)
MonitorSwitcher.exe --tray            start hidden in the tray
```

## Good to know

- **Resolution, refresh rate and position** come from Windows, which remembers them for each combination of monitors. If they're wrong the first time you use a group, set them in Windows display settings while that group is active.
- **If a monitor isn't detected**, the switch is cancelled and nothing changes. Some monitors disappear from Windows when powered off.
- **If a switch fails**, the app tries to put your previous monitors back.
- **Moving a cable to another port** makes the monitor appear as a new one. Add it to your groups, then use **Forget** on the old entry.
- **Settings** are in `%APPDATA%\MonitorSwitcher\MonitorSwitcher.json`, separately for each Windows user. You can move or replace the `.exe` without losing them. Settings that an earlier version saved next to the `.exe` are copied there the first time you run this one.
- **Windows may warn about an unknown publisher** when someone else first runs it, because the `.exe` isn't code-signed.

## Building

```powershell
.\build.ps1          # builds dist\MonitorSwitcher.exe
.\build.ps1 -Test    # also runs the self-test, which never changes your monitors
```

This uses the C# compiler included with Windows, so no SDK is needed. That compiler only supports C# 5.

## Releasing

Every push to `main` is built and tested by GitHub Actions. To publish a release, push a version tag:

```powershell
git tag v1.0.0
git push origin v1.0.0
```

## License

[MIT](LICENSE)
