# UltraSplit

UltraSplit divides the primary display into two equal work areas. On a 5120 × 1440 desktop at 100% scale, each half is 2560 pixels wide. The repository includes a Windows tray app and a GNOME Shell 51 extension for Ubuntu.

## Windows

From the repository root, build and launch the portable app in Windows PowerShell on Windows 10 or 11. The build uses the .NET Framework compiler included with Windows.

```powershell
.\windows\build.ps1
.\windows\bin\UltraSplit.exe
```

| To | Action |
| --- | --- |
| Fill the left or right half | Focus a resizable window on the primary display and press **Ctrl+Alt+Left** or **Ctrl+Alt+Right**. |
| Maximize into the current half | Maximize the active window normally. Its center before maximizing selects the half. |
| Restore the original size and position | Press **Ctrl+Alt+Down** while the split window is active. |
| Maximize across the whole screen | Hold **Shift** through the maximize action. |
| Use only the placement shortcuts | Right-click the UltraSplit notification icon and clear **Split when maximizing** for this session. |
| Quit | Choose **Exit UltraSplit** in the tray menu. |

On a primary display with a bottom-aligned Windows taskbar, Explorer supplies the left half’s Start button, pinned apps and running-window buttons. UltraSplit limits Explorer’s visible region and places the right-hand window list beside it. Additional monitors get their own app bars. Window centers determine the owning half. Dragging a window between regions transfers its button, and minimized windows retain their previous region.

Explorer’s original notification area stays at the far right of the primary display. The left half and other monitors show a live, DPI-scaled view of that area, including promoted app icons, overflow, network, volume, date and time. Click a mirrored control to invoke its Windows action. Flyouts open at Explorer’s native tray location. Right-clicks are forwarded at the corresponding native icon. UltraSplit uses its independent taskbars if the native tray layout is unavailable. Close DisplayFusion before starting UltraSplit.

Right-click the background of an UltraSplit bar and choose **Exit UltraSplit** to restore Explorer’s full taskbar. A recovery process restores the window region and migrated task buttons after an unexpected exit.

UltraSplit recalculates the midpoint from the current primary work area. When the resolution, scaling, or available taskbar space changes, windows placed with UltraSplit refit their assigned half. Manually moving or resizing a placed window releases it from that half. The bars follow the current monitor layout.

UltraSplit observes the current positions of already-open windows when it starts. A reopened window can recover its own monitor and rectangle when its executable, window class and a recent window title uniquely identify a free saved record. This allows Chrome windows with different active-tab titles to return in a different order. Distinct browser window names or active-tab titles help distinguish similar windows. A window with an unrecognized or ambiguous title keeps the position the application chose. UltraSplit stores salted fingerprints of up to twelve recent titles per window in HKCU under `Software\UltraSplit\Positions`. Older placement records acquire identities as their windows are observed.

The companion Start buttons open a searchable installed-app launcher within the clicked region. Explorer handles Start on the left. Companion task buttons group windows of the same application within each region. Hover to preview its windows or click a grouped button to choose one. Click a single-window button to activate, minimize or restore it.

Automatic splitting watches maximize transitions on the focused primary-display window. Apps that launch already maximized can be placed with the shortcuts. Elevated windows may reject placement, and apps with a minimum width larger than a half can extend across the divider. The tray menu indicates if another program already owns a shortcut. Ctrl+Alt+Down restores the pre-split bounds recorded during the current run.

## Ubuntu installation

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

1. Click the grid button on either taskbar for the GNOME Activities Overview, just like pressing Super. Type to search or select an open window.
2. Click maximize or double-click the title bar. The window fills its half above the taskbar. Restore it with the same control.
3. Drag a restored window across the center. Its task button follows the window center. Click the button to focus, minimize or restore it.
4. Hold Shift while maximizing a restored window to fill the entire work area. Release Shift after the window maximizes.
5. Click a browser video's fullscreen button to fill its half and hide that taskbar. Hold Shift as you click to cover the whole display. Release Shift once fullscreen starts. Press Escape to leave video fullscreen.
6. Click the status icons on either bar to open GNOME Quick Settings for network, audio, Bluetooth and other available devices. Click the clock for the calendar and notifications. The power button provides Settings, Log Out and available session actions.
7. When the window list fills up, use the arrows to reach more windows. They disappear when all the buttons fit.

## Snap Layouts

Press **Super+Z** with a resizable window active or right-click its running taskbar button and select **Snap Layouts**. On supported title bars, pause over maximize for about 400 ms to show the picker below it. A normal maximize click still fills one half.

Hover a zone for a full-size preview and its dimensions in logical pixels. Click to move and resize just that window. The other windows stay put. Move away to dismiss a hover picker. With the shortcut or taskbar picker, use the arrow keys or Tab to cycle through zones, Enter to apply, or Escape to cancel.

| Layout | Available zones |
| --- | --- |
| Thirds | Three equal columns |
| Quarters | Four equal columns |
| Grid | Two rows of two |
| Center focus | 25%, 50%, 25% |
| Wide left | Two thirds, one third |
| Wide right | One third, two thirds |

Each layout spans the primary display above the taskbars. Gray zones are unavailable when the app reports a larger minimum size. Some apps enforce their own size or aspect ratio.

GNOME does not report individual client-side title bar buttons. Hover estimates the maximize location on the focused window using the configured button order and typical GTK or browser spacing. Use Super+Z or the running window's menu for custom title bars. If another extension owns Super+Z, the other entry points remain available.

## Browser fullscreen

On the primary display, UltraSplit uses GNOME's browser classification and known browser window classes. It handles a browser's native fullscreen request regardless of the video site. The opposite taskbar remains available. A player that only enlarges an element within the page (such as theater mode) stays under the site's control.

GNOME does not identify the content of a fullscreen tab. The same rule applies to F11, presentations and browser games. To switch widths, exit fullscreen and enter again with or without Shift. Some sites or browsers may assign their own Shift shortcuts. Native games, standalone media players and other non-browser apps keep their normal fullscreen behavior.

## Favorites and indicators

Both taskbars follow the GNOME Dash favorites list. Right-click a pin or a task button to open the GNOME app menu and pin or unpin it. Reorder favorites in the overview. Click a pin to focus a local window or launch the app on that side. Middle-click to request a new window. Pinned launchers and running window buttons are separate.

UltraSplit moves the three GNOME panel groups to the bottom and mirrors them on the other half. The actual controls follow the mouse into either copy. This lets newly installed app indicators and extensions use their own menus without a list of supported apps. The same panel state is shared across both halves. Apps must publish a GNOME panel indicator or use a compatible tray extension to appear in the status area. Disabling UltraSplit returns the groups to the top.

## Reopen apps at login

**Reopen apps at login** is on by default. Use the power menu on either taskbar to switch it off. Turning it off clears the list of apps to reopen and leaves individual window placement memory enabled.

After installing the update, sign out and back in once to load it. From that session onward, UltraSplit tracks the normal app windows on the primary display, including minimized windows and windows on other workspaces. Close an app before logout to leave it out of the next session. Background services and tray-only processes are outside this list.

At the next GNOME login, UltraSplit waits briefly for startup apps and requests the remaining windows from GNOME. It uses installed desktop app IDs, never saved shell commands. It restores the workspace when available, minimized state, side, position, size and maximization. Apps that support multiple windows may receive additional new-window requests. A single-instance app or an app with its own slow session restore may reopen a different number of windows.

For Google Chrome and Chromium, UltraSplit waits for browser-managed windows together and avoids creating extra blank windows. With the standard Google Chrome launcher it requests the previous session once at login. Custom launchers keep their normal startup settings. If Chrome offers to recover after a crash, accept its restore prompt. Closed tabs, private windows and sessions the browser cannot recover may be missing.

UltraSplit recognizes the ChatGPT desktop app by its executable or app identifier when GNOME has trouble identifying it. It starts the installed ChatGPT desktop launcher at login.

The desktop application controls which documents, browser tabs, terminal sessions and unsaved changes return. Save your work before logging out. Apps without a matching visible desktop launcher cannot be relaunched automatically.

## Window memory

UltraSplit remembers the side, size, position and maximize state of normal primary-display windows with a desktop app ID. Reopening a matching window restores the saved layout. Choosing a specific side via a pin takes priority. At login, Chrome and Chromium windows are matched by a fingerprint of the active tab title, then by relative position and size. Allow a few seconds for the windows to settle. Identical or changed titles can still trade places. Other apps use available slots in opening order.

The local GNOME Shell state file `ultrasplit-placements-v1` contains desktop IDs, slot numbers and geometry. While reopening is enabled, `ultrasplit-browser-v1` stores a random salt and SHA-256 fingerprints of Chrome and Chromium window titles. These stay local. Anyone with the file could check a guessed title. UltraSplit stores no readable titles, URLs or documents. The separate file `ultrasplit-session-v1` lists open app IDs, window slots, workspace indexes and minimized flags. The switch is stored in `ultrasplit-reopen`. To clear the history, disable UltraSplit and remove the four files from `$XDG_DATA_HOME/gnome-shell` (normally `~/.local/share/gnome-shell`).

## Scope

- Uses Mutter's external window constraints so maximized windows retain native restore behavior. Applications still see one physical monitor.
- Shows normal windows from the current workspace on the primary monitor. Dialogs stay with their parent. Secondary displays keep their usual maximize behavior.
- Launch placement relies on GNOME matching a new window to its desktop app within ten seconds. Single-instance apps may focus an existing window. Apps with unusual window management or large minimum sizes may behave differently.
- Shift detection depends on the app forwarding the maximize request while the modifier is held.
- The native panel is shared. Mouse interaction is supported. Touch input and extensions that replace the entire panel may behave differently.

## Development

Run `make test` for geometry, placement, fullscreen, login restore and layout checks and `make pack` for a GNOME extension ZIP. The steps above double as a manual smoke test. Check both bars with two simultaneous maximized windows, switch workspaces, then disable the extension with a window maximized and verify the entire work area is restored.
