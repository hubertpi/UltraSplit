# UltraSplit

A GNOME Shell 51 extension for using the primary display as two equal work areas. On a 5120 × 1440 desktop at 100% scale, each half is 2560 pixels wide. Both halves share one wallpaper, workspace and desktop.

## Install from source

Run these commands from the repository root as your normal desktop user.

```sh
make test
make install
```

Alternatively, install a packaged build with `gnome-extensions install ultrasplit@hubertpi.shell-extension.zip`. Sign out and back in so GNOME discovers the extension. If you already run Dash to Panel or a bottom dock, turn it off in Extensions before enabling UltraSplit to avoid overlapping panels.

```sh
gnome-extensions enable ultrasplit@hubertpi
```

To restore normal behavior, run `gnome-extensions disable ultrasplit@hubertpi` and re-enable any panel you turned off. To remove the files, run `gnome-extensions uninstall ultrasplit@hubertpi`.

## Try it

1. Click the grid on each bottom bar. Search for an app and press Enter or click a result. New windows should open on the selected side.
2. Click maximize or double-click the title bar. The window fills its half above the taskbar. Restore it with the same control.
3. Drag a restored window across the center. Its task button follows the window center. Click the button to focus, minimize or restore it.
4. Hold Shift while maximizing a restored window to fill the entire work area. Release Shift after the window maximizes.
5. Enter true fullscreen in a video player or game to cover the entire monitor, including both taskbars.
6. Click the status icons on either bar to open GNOME Quick Settings for network, audio, Bluetooth and other available devices. Click the clock for the calendar and notifications. The power button provides Settings, Log Out and available session actions.
7. When the window list fills up, use the arrows to reach more windows. They disappear when all the buttons fit.

## Scope

- Uses Mutter's external window constraints so maximized windows retain native restore behavior. Applications still see one physical monitor.
- Shows normal windows from the current workspace on the primary monitor. Dialogs stay with their parent. Secondary displays keep their usual maximize behavior.
- Launch placement relies on GNOME matching a new window to its desktop app within ten seconds. Single-instance apps may focus an existing window. Apps with unusual window management or large minimum sizes may behave differently.
- Shift detection depends on the app forwarding the maximize request while the modifier is held. Browser video fullscreen uses the entire display.
- GNOME's top panel stays available. Third-party tray icons and other extensions stay in their original locations.

## Development

Run `make test` for geometry checks and `make pack` for a GNOME extension ZIP. The steps above double as a manual smoke test. Check both bars with two simultaneous maximized windows, switch workspaces, then disable the extension with a window maximized and verify the entire work area is restored.
