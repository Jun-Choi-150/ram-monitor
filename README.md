# RAM Monitor

<details name="lang">
<summary><b>English</b></summary>
<br>

A tiny, lightweight Windows 11 taskbar app that shows **only your RAM usage**, right next to the system tray.

<p align="center">
  <img src="docs/taskbar.png" alt="RAM 48% shown on the Windows 11 taskbar, just left of the system tray">
</p>

- About 2–5 MB of memory and almost 0% CPU
- No extra runtime or admin rights needed
- The text changes color when usage passes a threshold, so you notice right away (default: light red at 90% or more)
- English and Korean UI (picked automatically from your Windows display language)

## Download

**[Download RamMonitor-Setup.exe](https://github.com/Jun-Choi-150/ram-monitor/releases/latest/download/RamMonitor-Setup.exe)** (installer, recommended)

To run it without installing, download [RamMonitor.exe](https://github.com/Jun-Choi-150/ram-monitor/releases/latest/download/RamMonitor.exe) and run it from any folder. All versions are on the [Releases](https://github.com/Jun-Choi-150/ram-monitor/releases) page.

> If **"Windows protected your PC"** appears the first time you run it, click **More info → Run anyway**. Windows shows this because the app is a personal project without code signing.

## Usage

- Once it's running, your RAM usage appears on the taskbar. Hover over it to see details such as `10.2 GB of 15.9 GB in use`.
- **Right-click** the text for **Free up memory** / **Settings** / **Exit**. Double-click opens Settings.
- You can close the settings window that opens on first launch; the taskbar display keeps running.
- To uninstall: Windows Settings > Apps > Installed apps > **RAM Monitor** > Uninstall

<details>
<summary><b>Settings in detail</b></summary>
<br>

<p align="center">
  <img src="docs/settings.en.png" alt="RAM Monitor settings window">
</p>

Changes preview on the taskbar right away and are kept only when you click **Save**. **Cancel** puts everything back.

### Presets (one click to apply)

| Preset | Look | Color change |
| --- | --- | --- |
| **Simple** (default) | Same font and color as the taskbar clock | Light red at 90%+ |
| **Crisp** | Slightly larger, bolder text (Semibold 10pt) | Orange at 80%+, light red at 90%+ |
| **Accent** | Text in your Windows accent color (Semibold) | Orange at 80%+, light red at 90%+ |

### Color modes

| Mode | Behavior |
| --- | --- |
| Single color | Always the color you picked, whatever the usage |
| 2 levels · danger only | Base color normally, light red at or above the **danger** threshold |
| 3 levels · warning + danger | Base color normally, orange at or above the **warning** threshold, light red at or above the **danger** threshold |

- **Base color**: Auto (black on a light taskbar, white on a dark one) / Windows accent color / Custom
- **Warning and danger colors**: Auto (orange and light red to match the theme), or click a swatch to pick your own
- **Thresholds (%)**: pick from the list or type a value (50–99). Recommended: 80% or more is high (warning), 90% or more is very high (danger)

### Other settings

| Setting | Description |
| --- | --- |
| Language | **Auto** (follows your Windows display language, default) / Korean / English. The settings window switches right away, and the right-click menu and tooltip follow. |
| Font, Size, Bold | Size from 6 to 30 pt |
| Prefix | Text before the number (default `RAM`). Change it, or **leave it empty to show just the number**, like `77%` |
| Position | **Right (next to tray)** or **Far left**. If the weather widget is at the far left, move past it with **X** (usually 120–200) |
| X / Y | Fine-tune the position in pixels. X: + moves right, − moves left. Y: + moves down, − moves up (Y: −20 to 20) |
| Monitor | **Main monitor** (default) / **All monitors** / a specific monitor. To show it on other monitors, turn on "Show my taskbar on all displays" in Windows Settings > Personalization > Taskbar > Taskbar behaviors. If the chosen monitor isn't available, it shows on the main monitor. |
| Show only above the threshold | Stays hidden until usage passes the threshold. While it's hidden, run RAM Monitor again from the Start menu to open Settings. |
| Add 'Free up memory' to the right-click menu | On by default |
| Automatically free up memory above the danger level | Off by default (available in the 2- and 3-level color modes) |
| Start with Windows | When on, only the taskbar display appears when your PC starts, without the settings window. |

Settings are stored in the registry under `HKCU\Software\RamMonitor`.

### Free up memory

Right-click → **Free up memory** empties memory held by programs you aren't using right now. When it's done, the taskbar briefly shows how much was freed, like `1.9 GB freed`. It works the same way as "Boost" in Microsoft PC Manager.

- With automatic cleanup on, it runs when usage stays above the danger level for more than 10 seconds. It leaves the program you're using alone and waits at least 30 minutes before running again.
- It runs without admin rights, so it only touches programs under your own account and leaves the taskbar, Start menu and input method (IME) alone.
- The memory comes back as those programs are used again, so **the effect is temporary**. A cleaned-up program may be briefly slow the next time you use it.

### Install · Update · Uninstall

| Task | How |
| --- | --- |
| Install | Run `RamMonitor-Setup.exe` → **Install** (installs to `%LOCALAPPDATA%\Programs\RamMonitor`, for the current user only) |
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
| `src\Common.cs` | Win32 API declarations, dialog templates, startup registration, UI language |
| `tools\MakeIcon.cs` | Icon (`src\app.ico`) generator |

The way it attaches a window to the Windows 11 taskbar is based on [TrafficMonitor](https://github.com/zhongyang219/TrafficMonitor).

1. Puts a transparent layered window inside the taskbar window (`Shell_TrayWnd`) as a child, just left of the notification area (`TrayNotifyWnd`).
2. Reads usage every second with `GlobalMemoryStatusEx` (the same measure as Task Manager: total − available) and redraws only when the text or color changes.
3. Draws the text in the taskbar clock's font (Segoe UI Variable Text) and opacity so it looks like part of Windows.
4. Re-attaches automatically to the new taskbar when Explorer restarts (`TaskbarCreated`).
5. Attaches the same way to taskbars on other monitors (`Shell_SecondaryTrayWnd`), with a separate font when the display scale (DPI) differs.
6. Free up memory calls `EmptyWorkingSet` on each process from a background thread (`PROCESS_SET_QUOTA` access).

</details>

<br>

</details>

<details name="lang" open>
<summary><b>한국어</b></summary>
<br>

Windows 11 작업 표시줄에 **RAM 사용량만** 작게 띄워 주는 초경량 프로그램입니다.

<p align="center">
  <img src="docs/taskbar.png" alt="작업 표시줄 알림 영역 왼쪽에 RAM 48%가 표시된 모습">
</p>

- 메모리 약 2~5MB, CPU 사용 거의 0%
- 추가 설치 · 관리자 권한 필요 없음
- 사용량이 기준을 넘으면 글자 색이 바뀌어 바로 알 수 있음 (기본: 90% 이상 연한 빨강)
- 한국어 · 영어 화면 지원 (Windows 표시 언어에 맞춰 자동으로 고름)

## 다운로드

**[RamMonitor-Setup.exe 다운로드](https://github.com/Jun-Choi-150/ram-monitor/releases/latest/download/RamMonitor-Setup.exe)** (설치용, 추천)

설치 없이 쓰려면 [RamMonitor.exe](https://github.com/Jun-Choi-150/ram-monitor/releases/latest/download/RamMonitor.exe)를 받아 원하는 폴더에서 실행하세요. 모든 버전은 [Releases](https://github.com/Jun-Choi-150/ram-monitor/releases)에 있습니다.

> 처음 실행할 때 **"Windows의 PC 보호"** 창이 뜨면 **추가 정보 → 실행**을 누르세요. 코드 서명이 없는 개인 제작 프로그램이라 나오는 안내입니다.

## 사용법

- 실행하면 작업 표시줄에 사용량이 나타납니다. 글자에 마우스를 올리면 `10.2 GB / 15.9 GB` 같은 자세한 값이 보입니다.
- 글자를 **우클릭** → 메모리 정리 / 설정 / 종료 (더블클릭하면 설정)
- 처음 실행할 때 열리는 설정 창은 닫아도 표시가 계속됩니다.
- 제거: Windows 설정 > 앱 > 설치된 앱 > **RAM Monitor** > 제거

<details>
<summary><b>설정 자세히 보기</b></summary>
<br>

<p align="center">
  <img src="docs/settings.png" alt="RAM Monitor 설정 창">
</p>

바꾸는 즉시 작업 표시줄에서 미리 보이고, **저장**을 눌러야 저장됩니다. **취소**하면 원래대로 돌아갑니다.

### 추천 스타일 (한 번 누르면 적용)

| 스타일 | 모양 | 색 변화 |
| --- | --- | --- |
| **심플** (기본값) | 작업 표시줄 시계와 같은 글꼴·색 | 90% 이상 연한 빨강 |
| **또렷하게** | 조금 크고 굵은 글씨 (Semibold 10pt) | 80% 이상 주황, 90% 이상 연한 빨강 |
| **강조색** | Windows 강조색 글씨 (Semibold) | 80% 이상 주황, 90% 이상 연한 빨강 |

### 색상 방식

| 방식 | 동작 |
| --- | --- |
| 단일 색 | 고른 색 그대로, 사용량과 상관없이 같은 색 |
| 2단계 · 위험만 | 평소엔 기본 색, **위험 기준 이상**이면 연한 빨강 |
| 3단계 · 주의 + 위험 | 평소엔 기본 색, **주의 기준 이상** 주황, **위험 기준 이상** 연한 빨강 |

- **기본 색**: 자동(작업 표시줄이 밝으면 검정, 어두우면 흰색) / Windows 강조색 / 직접 선택
- **주의·위험 색**: 자동(테마에 맞춘 주황·연한 빨강) 또는 색 견본을 눌러 직접 선택
- **기준(%)**: 목록에서 고르거나 직접 입력 (50~99). 추천은 80% 이상 높음(주의), 90% 이상 과다(위험)

### 그 밖의 설정

| 설정 | 설명 |
| --- | --- |
| 언어 | **자동**(Windows 표시 언어를 따름, 기본) / 한국어 / 영어. 바꾸면 설정 창이 바로 그 언어로 바뀌고, 우클릭 메뉴와 툴팁도 같은 언어로 나옵니다. |
| 글꼴 · 글자 크기 · 굵게 | 글자 크기는 6~30pt |
| 앞 글자 | 숫자 앞에 붙는 글자 (기본 `RAM`). 바꾸거나, **비우면 `77%`처럼 숫자만** 표시 |
| 위치 | **오른쪽**(알림 영역 옆) 또는 **왼쪽 끝**. 왼쪽 끝에 날씨(위젯)가 있으면 `가로` 값으로 옆으로 옮깁니다 (보통 120~200) |
| 가로 / 세로 | 위치 미세 조정(픽셀). 가로 +는 오른쪽 / -는 왼쪽, 세로 +는 아래 / -는 위 (세로는 -20~20) |
| 모니터 | **주 모니터**(기본) / **모든 모니터** / 특정 모니터. 보조 모니터에 표시하려면 Windows 설정 > 개인 설정 > 작업 표시줄 > 작업 표시줄 동작의 "모든 디스플레이에 작업 표시줄 표시"를 켜야 합니다. 고른 모니터가 없으면 주 모니터에 표시합니다. |
| 기준을 넘었을 때만 표시 | 평소에는 숨기고 기준을 넘으면 나타납니다. 숨겨져 있을 때는 시작 메뉴에서 RAM Monitor를 다시 실행하면 설정 창이 열립니다. |
| 우클릭 메뉴에 '메모리 정리' 넣기 | 기본 켜짐 |
| 위험 기준을 넘으면 자동으로 메모리 정리 | 기본 꺼짐 (색상 방식이 2단계·3단계일 때) |
| Windows 시작 시 자동 실행 | 켜면 컴퓨터를 켤 때 설정 창 없이 표시만 나타납니다. |

설정은 레지스트리 `HKCU\Software\RamMonitor`에 저장됩니다.

### 메모리 정리

우클릭 → **메모리 정리**를 누르면 지금 쓰지 않는 프로그램이 차지한 메모리를 비우고, 끝나면 `1.9GB 확보`처럼 잠깐 보여 줍니다. Microsoft PC 관리자의 "부스트"와 같은 방식입니다.

- 자동 정리를 켜면 사용량이 위험 기준을 10초 넘게 넘을 때 자동으로 정리합니다. 지금 쓰는 프로그램은 건드리지 않고, 한 번 정리하면 30분 동안은 다시 하지 않습니다.
- 관리자 권한 없이 동작하므로 내 계정의 프로그램만 정리하고, 작업 표시줄·시작 메뉴·입력기(한글)는 건드리지 않습니다.
- 비운 메모리는 그 프로그램을 다시 쓰면 돌아오므로 **효과는 잠깐**입니다. 정리된 프로그램은 다음에 쓸 때 잠깐 느릴 수 있습니다.

### 설치 · 업데이트 · 제거

| 작업 | 방법 |
| --- | --- |
| 설치 | `RamMonitor-Setup.exe` 실행 → **설치** (`%LOCALAPPDATA%\Programs\RamMonitor`, 현재 사용자에게만 설치) |
| 업데이트 | 새 버전의 `RamMonitor-Setup.exe`를 그대로 실행 (설정과 자동 실행 여부 유지) |
| 제거 | Windows 설정 > 앱 > 설치된 앱 > **RAM Monitor** > 제거 (설정과 시작 프로그램 등록도 함께 삭제) |

</details>

<details>
<summary><b>직접 빌드 · 동작 원리</b></summary>
<br>

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1
```

Windows에 기본 포함된 C# 컴파일러(`csc.exe`, .NET Framework 4.x)로 `dist\RamMonitor.exe`와 `dist\RamMonitor-Setup.exe`를 만듭니다. SDK나 Visual Studio는 필요 없습니다.

| 파일 | 내용 |
| --- | --- |
| `src\RamMonitor.cs` | 작업 표시줄 표시, 단계별 색, 우클릭 메뉴, 설정 창 |
| `src\Setup.cs` | 설치/제거 프로그램 (앱 exe를 리소스로 포함) |
| `src\Common.cs` | Win32 API 선언, 대화상자 템플릿, 시작 프로그램 등록, 화면 언어 선택 |
| `tools\MakeIcon.cs` | 아이콘(`src\app.ico`) 생성 도구 |

[TrafficMonitor](https://github.com/zhongyang219/TrafficMonitor)가 Windows 11 작업 표시줄에 창을 붙이는 방식을 참고했습니다.

1. 작업 표시줄 창(`Shell_TrayWnd`)의 자식으로 투명한 레이어드 창을 넣고, 알림 영역(`TrayNotifyWnd`) 바로 왼쪽에 배치합니다.
2. 1초마다 `GlobalMemoryStatusEx`로 사용량(작업 관리자와 같은 기준: 전체 − 사용 가능)을 읽고, 글자나 색이 바뀔 때만 다시 그립니다.
3. 글자는 작업 표시줄 시계와 같은 글꼴(Segoe UI Variable Text)과 불투명도로 그려 기본 UI처럼 보이게 합니다.
4. 탐색기가 다시 시작되면(`TaskbarCreated`) 새 작업 표시줄에 자동으로 다시 붙습니다.
5. 보조 모니터 작업 표시줄(`Shell_SecondaryTrayWnd`)에도 같은 방식으로 붙고, 배율(DPI)이 다르면 글꼴을 따로 만듭니다.
6. 메모리 정리는 별도 스레드에서 각 프로세스에 `EmptyWorkingSet`을 호출합니다(`PROCESS_SET_QUOTA` 권한).

</details>

</details>
