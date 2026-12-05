# RAM Monitor

[한국어](README.md) | **English**

A tiny, lightweight Windows 11 taskbar app that shows **only your RAM usage**, right next to the system tray.

<p align="center">
  <img src="docs/taskbar.png" alt="RAM 48% shown on the Windows 11 taskbar, just left of the system tray">
</p>

- About 2–5 MB of memory and almost 0% CPU
- No extra runtime or admin rights needed
- The text changes color when usage passes a threshold, so you notice right away (default: light red at 90% or more)

> The app's menus and settings window are in Korean. The Korean label for each option is shown in parentheses below.

## Download

**[Download RamMonitor-Setup.exe](https://github.com/Jun-Choi-150/ram-monitor/releases/latest/download/RamMonitor-Setup.exe)** (installer, recommended)

To run it without installing, download [RamMonitor.exe](https://github.com/Jun-Choi-150/ram-monitor/releases/latest/download/RamMonitor.exe) and run it from any folder. All versions are on the [Releases](https://github.com/Jun-Choi-150/ram-monitor/releases) page.

> If **"Windows protected your PC"** appears the first time you run it, click **More info → Run anyway**. Windows shows this because the app is a personal project without code signing.

## Usage

- Once it's running, your RAM usage appears on the taskbar. Hover over it to see details such as `10.2 GB / 15.9 GB`.
- **Right-click** the text for Free up memory (메모리 정리) / Settings (설정) / Exit (종료). Double-click opens Settings.
- You can close the settings window that opens on first launch; the taskbar display keeps running.
- To uninstall: Windows Settings > Apps > Installed apps > **RAM Monitor** > Uninstall

<details>
<summary><b>Settings in detail</b></summary>
<br>

<p align="center">
  <img src="docs/settings.png" alt="RAM Monitor settings window (Korean UI)">
</p>

Changes preview on the taskbar right away and are kept only when you click **Save (저장)**. **Cancel (취소)** puts everything back.

### Presets (one click to apply)

| Preset | Look | Color change |
| --- | --- | --- |
| **Simple** (심플, default) | Same font and color as the taskbar clock | Light red at 90%+ |
| **Crisp** (또렷하게) | Slightly larger, bolder text (Semibold 10pt) | Orange at 80%+, light red at 90%+ |
| **Accent** (강조색) | Text in your Windows accent color (Semibold) | Orange at 80%+, light red at 90%+ |

### Color modes (색상 방식)

| Mode | Behavior |
| --- | --- |
| Single color (단일 색) | Always the color you picked, whatever the usage |
| 2 levels · danger only (2단계 · 위험만) | Base color normally, light red at or above the **danger** threshold |
| 3 levels · warning + danger (3단계 · 주의 + 위험) | Base color normally, orange at or above the **warning** threshold, light red at or above the **danger** threshold |

- **Base color (기본 색)**: Auto (자동: black on a light taskbar, white on a dark one) / Windows accent color (Windows 강조색) / Custom (직접 선택)
- **Warning (주의) and danger (위험) colors**: Auto (orange and light red to match the theme), or click a swatch to pick your own
- **Thresholds (%)**: pick from the list or type a value (50–99). Recommended: 80% or more is high (높음, warning), 90% or more is too high (과다, danger)

### Other settings

| Setting | Description |
| --- | --- |
| Font, size, bold (글꼴, 글자 크기, 굵게) | Size from 6 to 30 pt |
| Label (앞 글자) | Text before the number (default `RAM`). Change it, or **leave it empty to show just the number**, like `77%` |
| Position (위치) | **Right** (오른쪽, next to the system tray) or **Far left** (왼쪽 끝). If the weather widget is at the far left, move past it with the X offset (usually 120–200) |
| X / Y offset (가로 / 세로) | Fine-tune the position in pixels. X: + moves right, − moves left. Y: + moves down, − moves up (Y: −20 to 20) |
| Monitor (모니터) | **Main monitor** (주 모니터, default) / **All monitors** (모든 모니터) / a specific monitor (e.g. 왼쪽 모니터 = left monitor). To show it on other monitors, turn on "Show my taskbar on all displays" in Windows Settings > Personalization > Taskbar > Taskbar behaviors. If the chosen monitor isn't available, it shows on the main monitor. |
| Show only above the threshold (기준을 넘었을 때만 표시) | Stays hidden until usage passes the threshold. While it's hidden, run RAM Monitor again from the Start menu to open Settings. |
| Add 'Free up memory' to the right-click menu (우클릭 메뉴에 '메모리 정리' 넣기) | On by default |
| Free up memory automatically above the danger threshold (위험 기준을 넘으면 자동으로 메모리 정리) | Off by default (available in the 2- and 3-level color modes) |
| Start with Windows (Windows 시작 시 자동 실행) | When on, only the taskbar display appears when your PC starts, without the settings window. |

Settings are stored in the registry under `HKCU\Software\RamMonitor`.

### Free up memory

Right-click → **Free up memory (메모리 정리)** empties memory held by programs you aren't using right now. When it's done, the taskbar briefly shows how much was freed, like `1.9GB 확보` ("1.9 GB freed"). It works the same way as "Boost" in Microsoft PC Manager.

- With automatic cleanup on, it runs when usage stays above the danger threshold for more than 10 seconds. It leaves the program you're using alone and waits at least 30 minutes before running again.
- It runs without admin rights, so it only touches programs under your own account and leaves the taskbar, Start menu and input method (IME) alone.
- The memory comes back as those programs are used again, so **the effect is temporary**. A cleaned-up program may be briefly slow the next time you use it.

### Install · Update · Uninstall

| Task | How |
| --- | --- |
| Install | Run `RamMonitor-Setup.exe` → **Install (설치)** (installs to `%LOCALAPPDATA%\Programs\RamMonitor`, for the current user only) |
| Update | Run the new version's `RamMonitor-Setup.exe` (your settings and startup choice are kept) |
| Uninstall | Windows Settings > Apps > Installed apps > **RAM Monitor** > Uninstall (also removes settings and the startup entry) |

</details>

<details>
<summary><b>Build it yourself · How it works</b></summary>
<br>

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1
```

This builds `dist\RamMonitor.exe` and `dist\RamMonitor-Setup.exe` with the C# compiler that comes with Windows (`csc.exe`, .NET Framework 4.x). No SDK or Visual Studio needed.

| File | Contents |
| --- | --- |
| `src\RamMonitor.cs` | Taskbar display, level colors, right-click menu, settings window |
| `src\Setup.cs` | Installer and uninstaller (carries the app exe as a resource) |
| `src\Common.cs` | Win32 API declarations, dialog templates, startup registration |
| `tools\MakeIcon.cs` | Icon (`src\app.ico`) generator |

The way it attaches a window to the Windows 11 taskbar is based on [TrafficMonitor](https://github.com/zhongyang219/TrafficMonitor).

1. Puts a transparent layered window inside the taskbar window (`Shell_TrayWnd`) as a child, just left of the notification area (`TrayNotifyWnd`).
2. Reads usage every second with `GlobalMemoryStatusEx` (the same measure as Task Manager: total − available) and redraws only when the text or color changes.
3. Draws the text in the taskbar clock's font (Segoe UI Variable Text) and opacity so it looks like part of Windows.
4. Re-attaches automatically to the new taskbar when Explorer restarts (`TaskbarCreated`).
5. Attaches the same way to taskbars on other monitors (`Shell_SecondaryTrayWnd`), with a separate font when the display scale (DPI) differs.
6. Free up memory calls `EmptyWorkingSet` on each process from a background thread (`PROCESS_SET_QUOTA` access).

</details>
