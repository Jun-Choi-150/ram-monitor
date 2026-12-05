// RamMonitor.cs — Windows 11 작업 표시줄(알림 영역 바로 왼쪽)에 현재 RAM 사용량만 표시하는 초경량 프로그램
//
// 작업 표시줄에 붙이는 방식은 TrafficMonitor(github.com/zhongyang219/TrafficMonitor)의 Windows 11 방식을 참고:
//   작업 표시줄 창(Shell_TrayWnd)의 자식으로 투명(레이어드) 창을 넣고, 알림 영역(TrayNotifyWnd) 옆(또는 왼쪽 끝)에 둔다.
// - 1초마다 GlobalMemoryStatusEx 로 사용량을 읽고, 글자나 색이 바뀔 때만 다시 그린다.
// - 사용량이 기준(%)을 넘으면 단계별 색(주의 / 위험)으로 바뀐다. 원하면 기준을 넘을 때만 나타나게 할 수 있다.
// - 탐색기가 다시 시작되면(TaskbarCreated) 자동으로 다시 붙는다.
// - 표시할 모니터: 주 모니터 / 모든 모니터 / 고른 모니터. 보조 모니터는 Shell_SecondaryTrayWnd 에 붙이고, 시계 바로 왼쪽에 둔다.
// - 메모리 정리(우클릭 메뉴 / 위험 기준을 넘으면 자동, 30분에 한 번까지): 내 계정 프로그램의 작업 집합을 비운다. 관리자 권한은 쓰지 않는다.
// - 화면 언어: 자동(Windows 표시 언어) / 한국어 / English. 설정 창에서 바꾸면 창을 새 언어로 다시 만든다.
// - 설정은 HKCU\Software\RamMonitor 에 저장한다.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.Win32;

[assembly: System.Reflection.AssemblyTitle("RAM Monitor")]
[assembly: System.Reflection.AssemblyDescription("Shows RAM usage on the taskbar")]
[assembly: System.Reflection.AssemblyProduct("RAM Monitor")]
[assembly: System.Reflection.AssemblyVersion("1.5.0.0")]
[assembly: System.Reflection.AssemblyFileVersion("1.5.0.0")]

namespace RamMonitor
{
    // 작업 표시줄 테마(밝게/어둡게)에 맞춘 기본 색. COLORREF = 0x00BBGGRR
    static class Palette
    {
        public static int Rgb(int r, int g, int b) { return r | (g << 8) | (b << 16); }
        public static int Text(bool dark) { return dark ? Rgb(255, 255, 255) : Rgb(0, 0, 0); }
        public static int Warn(bool dark) { return dark ? Rgb(0xFF, 0xB4, 0x54) : Rgb(0xC2, 0x5E, 0x00); }    // 주의: 주황
        public static int Danger(bool dark) { return dark ? Rgb(0xFF, 0x80, 0x80) : Rgb(0xE5, 0x48, 0x4D); }  // 위험: 연한 빨강
        public static readonly int Hint = Rgb(0x6E, 0x6E, 0x6E);
    }

    static class Fonts
    {
        static string clock, semibold;
        static bool semiboldNeedsBold;

        public static bool Exists(string face)
        {
            bool found = false;
            N.EnumFontProc cb = delegate { found = true; return 0; };
            var lf = new N.LOGFONT();
            lf.lfCharSet = 1;
            lf.lfFaceName = face;
            IntPtr dc = N.GetDC(IntPtr.Zero);
            N.EnumFontFamiliesEx(dc, ref lf, cb, IntPtr.Zero, 0);
            N.ReleaseDC(IntPtr.Zero, dc);
            GC.KeepAlive(cb);
            return found;
        }

        // Windows 11 작업 표시줄 시계와 같은 글꼴 (없으면 Segoe UI)
        public static string Clock
        {
            get
            {
                if (clock == null) clock = Exists("Segoe UI Variable Text") ? "Segoe UI Variable Text" : "Segoe UI";
                return clock;
            }
        }

        // 같은 계열의 Semibold (없으면 Segoe UI + 굵게)
        public static string Semibold { get { InitSemibold(); return semibold; } }
        public static bool SemiboldNeedsBold { get { InitSemibold(); return semiboldNeedsBold; } }

        static void InitSemibold()
        {
            if (semibold != null) return;
            if (Exists("Segoe UI Variable Text Semibold")) semibold = "Segoe UI Variable Text Semibold";
            else if (Exists("Segoe UI Semibold")) semibold = "Segoe UI Semibold";
            else { semibold = "Segoe UI"; semiboldNeedsBold = true; }
        }
    }

    sealed class Settings
    {
        public const int MinSize = 6, MaxSize = 30, MinPct = 50, MaxPct = 99;
        public const int BaseAuto = 0, BaseAccent = 1, BaseCustom = 2;
        public const int PosRight = 0, PosLeft = 1, MaxOffsetX = 500, MaxOffsetY = 20, MaxLabel = 12;
        public const int MonMain = 0, MonAll = 1, MonFirst = 2, MaxMonitors = 16;   // 표시할 모니터: 주 / 모두 / 왼쪽부터 n번째
        const string KeyPath = @"Software\RamMonitor";

        public string FontName = Fonts.Clock;
        public int FontSize = 9;                    // pt
        public bool Bold;
        public string Label = "RAM";                // 앞 글자 (비우면 숫자만: 77%)
        public int Position = PosRight;             // 0: 오른쪽(알림 영역 옆), 1: 왼쪽 끝
        public int OffsetX, OffsetY;                // 위치 미세 조정 (px, 100% 배율 기준 / +는 오른쪽·아래)
        public int Monitor = MonMain;               // 0: 주 모니터, 1: 모든 모니터, 2~: 왼쪽부터 (n-2)번째 모니터 (없으면 주 모니터)
        public int BaseMode = BaseAuto;             // 기본 글자 색: 자동(검정/흰색) / Windows 강조색 / 직접 선택
        public int Color;                           // 직접 선택한 기본 색 (COLORREF)
        public int Levels = 2;                      // 1: 단일 색, 2: 2단계(위험), 3: 3단계(주의 + 위험)
        public int WarnAt = 80, DangerAt = 90;      // 단계 기준 (%)
        public bool WarnAuto = true, DangerAuto = true;
        public int WarnColor = Palette.Warn(false), DangerColor = Palette.Danger(false);
        public bool AlertOnly;                      // 기준을 넘었을 때만 표시 (평소에는 숨김)
        public bool CleanMenu = true;               // 우클릭 메뉴에 '메모리 정리' 넣기
        public bool AutoClean;                      // 위험 기준을 넘으면 자동으로 메모리 정리 (30분에 한 번까지)
        public int Language = Lang.Auto;            // 화면 언어: 0 자동(Windows 표시 언어), 1 한국어, 2 English

        public Settings Clone() { return (Settings)MemberwiseClone(); }

        public string Text(int pct) { return Label.Length > 0 ? Label + " " + pct + "%" : pct + "%"; }

        public static Settings Load()
        {
            var s = new Settings();
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(KeyPath))
                {
                    if (k == null) return s;
                    string f = k.GetValue("FontName") as string;
                    if (!string.IsNullOrEmpty(f)) s.FontName = f;
                    s.FontSize = Clamp(Int(k, "FontSize", s.FontSize), MinSize, MaxSize);
                    s.Bold = Int(k, "Bold", 0) != 0;
                    string label = k.GetValue("Label") as string;
                    if (label != null) s.Label = label.Length > MaxLabel ? label.Substring(0, MaxLabel) : label;
                    s.Position = Clamp(Int(k, "Position", s.Position), PosRight, PosLeft);
                    s.OffsetX = Clamp(Int(k, "OffsetX", 0), -MaxOffsetX, MaxOffsetX);
                    s.OffsetY = Clamp(Int(k, "OffsetY", 0), -MaxOffsetY, MaxOffsetY);
                    s.Monitor = Clamp(Int(k, "Monitor", MonMain), MonMain, MonFirst + MaxMonitors - 1);
                    int legacyAuto = Int(k, "AutoColor", 1);   // 1.0 버전 설정 호환
                    s.BaseMode = Clamp(Int(k, "BaseMode", legacyAuto != 0 ? BaseAuto : BaseCustom), BaseAuto, BaseCustom);
                    s.Color = Int(k, "Color", 0) & 0xFFFFFF;
                    s.Levels = Clamp(Int(k, "Levels", s.Levels), 1, 3);
                    s.WarnAt = Clamp(Int(k, "WarnAt", s.WarnAt), MinPct, MaxPct);
                    s.DangerAt = Clamp(Int(k, "DangerAt", s.DangerAt), MinPct, MaxPct);
                    s.WarnAuto = Int(k, "WarnAuto", 1) != 0;
                    s.DangerAuto = Int(k, "DangerAuto", 1) != 0;
                    s.WarnColor = Int(k, "WarnColor", s.WarnColor) & 0xFFFFFF;
                    s.DangerColor = Int(k, "DangerColor", s.DangerColor) & 0xFFFFFF;
                    s.AlertOnly = Int(k, "AlertOnly", 0) != 0;
                    s.CleanMenu = Int(k, "CleanMenu", 1) != 0;
                    s.AutoClean = Int(k, "AutoClean", 0) != 0;
                    s.Language = Clamp(Int(k, "Language", Lang.Auto), Lang.Auto, Lang.English);
                }
            }
            catch { }
            return s;
        }

        public void Save()
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.CreateSubKey(KeyPath))
                {
                    k.SetValue("FontName", FontName);
                    Dw(k, "FontSize", FontSize);
                    Dw(k, "Bold", Bold ? 1 : 0);
                    k.SetValue("Label", Label);
                    Dw(k, "Position", Position);
                    Dw(k, "OffsetX", OffsetX);
                    Dw(k, "OffsetY", OffsetY);
                    Dw(k, "Monitor", Monitor);
                    Dw(k, "BaseMode", BaseMode);
                    Dw(k, "Color", Color);
                    Dw(k, "Levels", Levels);
                    Dw(k, "WarnAt", WarnAt);
                    Dw(k, "DangerAt", DangerAt);
                    Dw(k, "WarnAuto", WarnAuto ? 1 : 0);
                    Dw(k, "WarnColor", WarnColor);
                    Dw(k, "DangerAuto", DangerAuto ? 1 : 0);
                    Dw(k, "DangerColor", DangerColor);
                    Dw(k, "AlertOnly", AlertOnly ? 1 : 0);
                    Dw(k, "CleanMenu", CleanMenu ? 1 : 0);
                    Dw(k, "AutoClean", AutoClean ? 1 : 0);
                    Dw(k, "Language", Language);
                    k.DeleteValue("AutoColor", false);
                }
            }
            catch { }
        }

        static void Dw(RegistryKey k, string name, int v) { k.SetValue(name, v, RegistryValueKind.DWord); }
        static int Int(RegistryKey k, string name, int def) { object o = k.GetValue(name); return o is int ? (int)o : def; }
        public static int Clamp(int v, int lo, int hi) { return v < lo ? lo : v > hi ? hi : v; }
    }

    static class App
    {
        const string BarClass = "RamMonitor_Bar";
        const int TimerUpdate = 1, TimerTrim = 2;

        public static Settings Saved, Cur;      // Saved: 저장된 값, Cur: 지금 화면에 보이는 값(설정 창 미리보기 포함)
        public static bool DarkTaskbar;
        public static int AccentText;           // Windows 강조색(작업 표시줄 테마에 맞춘 밝기)
        public static string ExePath;
        public static IntPtr Instance, MainWnd;

        static Mutex mutex;
        static IntPtr tipWnd, settingsDlg;
        static readonly N.WndProc mainProc = MainWndProc, barProc = BarWndProc;
        static uint msgTaskbarCreated;

        // 표시 창: 작업 표시줄마다 하나 (주 모니터 Shell_TrayWnd, 보조 모니터 Shell_SecondaryTrayWnd)
        sealed class Bar
        {
            public IntPtr Taskbar, Wnd, Dib, DibBits;
            public bool Secondary, Hidden, Dirty = true;
            public int X = -1, Y = -1, W = -1, H = -1, DibW, DibH, TextY = int.MinValue, FontId = -1, LayoutKey = -1, ColorKey = -1;
            public string Name, Tip;
        }

        sealed class FontInfo
        {
            public IntPtr Font;
            public int Id, MaxTextW, TextHeight;
        }

        static readonly List<Bar> bars = new List<Bar>(4);
        static readonly List<IntPtr> targets = new List<IntPtr>(4);

        // 그리기 상태 (글꼴은 화면 배율(DPI)마다 따로 만든다)
        static IntPtr memDC, stockFont, curFont;
        static readonly Dictionary<int, FontInfo> fonts = new Dictionary<int, FontInfo>();
        static string fontName, fontLabel, sampleText = "RAM 100%", tipText;
        static int fontSize = -1, fontSerial, lastPct = -1, lastTipKey = -1, lastTipSerial = -1;
        static bool fontBold, dirty = true;
        static int previewStage = -1, previewUntil;   // 설정 창에서 색을 고르면 잠깐 그 단계 색으로 보여 줌

        // 메모리 정리: 숫자 자리에 잠깐 보여 줄 문구("정리 중", "1.2GB 확보")와 자동 정리 상태
        const int AutoCleanAfterMs = 10 * 1000, AutoCleanGapMs = 30 * 60 * 1000, FlashMs = 3000;
        const uint WM_APP_RELANG = 0x8010;          // 설정 창에서 언어를 바꾸면 새 언어로 창을 다시 만든다 (내부용)
        static string flashText, lastCleanTime;     // 마지막 정리 결과는 값으로 두고 툴팁을 만들 때 그 언어로 쓴다
        static int flashUntil, lastCleanAt, overSince, cleanSerial, lastFreedMb;
        static bool cleanedOnce, overDanger, lastCleanAuto;

        [STAThread]
        static int Main(string[] args)
        {
            bool argExit = false, argStartup = false;
            foreach (string a in args)
            {
                string s = a.Trim().ToLowerInvariant();
                if (s == "/exit") argExit = true;
                else if (s == Shared.StartupArg) argStartup = true;
            }

            bool createdNew;
            mutex = new Mutex(true, @"Local\RamMonitor_SingleInstance", out createdNew);
            if (!createdNew)
            {
                // 이미 실행 중이면 그쪽에 '설정 창 열기'(또는 종료)만 요청하고 끝낸다
                IntPtr other = N.FindWindow(Shared.MainWindowClass, null);
                if (other != IntPtr.Zero)
                {
                    uint pid;
                    N.GetWindowThreadProcessId(other, out pid);
                    N.AllowSetForegroundWindow(pid);
                    N.PostMessage(other, argExit ? Shared.WM_APP_EXIT : Shared.WM_APP_SETTINGS, IntPtr.Zero, IntPtr.Zero);
                }
                return 0;
            }
            if (argExit) return 0;

            Instance = N.GetModuleHandle(null);
            var path = new StringBuilder(1024);
            N.GetModuleFileName(IntPtr.Zero, path, path.Capacity);
            ExePath = path.ToString();
            N.InitCommonControls();

            ReadTheme();
            Saved = Settings.Load();
            Lang.Set(Saved.Language);
            Cur = Saved.Clone();
            msgTaskbarCreated = N.RegisterWindowMessage("TaskbarCreated");

            var wc = new N.WNDCLASSEX();
            wc.cbSize = Marshal.SizeOf(typeof(N.WNDCLASSEX));
            wc.hInstance = Instance;
            wc.lpfnWndProc = Marshal.GetFunctionPointerForDelegate(mainProc);
            wc.lpszClassName = Shared.MainWindowClass;
            N.RegisterClassEx(ref wc);
            wc.style = 0x0008;   // CS_DBLCLKS
            wc.lpfnWndProc = Marshal.GetFunctionPointerForDelegate(barProc);
            wc.hCursor = N.LoadCursor(IntPtr.Zero, (IntPtr)32512);   // IDC_ARROW
            wc.lpszClassName = BarClass;
            N.RegisterClassEx(ref wc);

            // 보이지 않는 관리용 창: 타이머, TaskbarCreated / 테마 변경 방송 수신
            MainWnd = N.CreateWindowEx(0x80 /*WS_EX_TOOLWINDOW*/, Shared.MainWindowClass, Shared.AppName,
                unchecked((int)0x80000000) /*WS_POPUP*/, 0, 0, 0, 0, IntPtr.Zero, IntPtr.Zero, Instance, IntPtr.Zero);
            if (MainWnd == IntPtr.Zero) return 1;

            SafeTick();
            N.SetTimer(MainWnd, (IntPtr)TimerUpdate, 1000, IntPtr.Zero);
            if (!argStartup) ShowSettings();
            ScheduleTrim(3000);

            N.MSG msg;
            while (N.GetMessage(out msg, IntPtr.Zero, 0, 0) > 0)
            {
                if (settingsDlg != IntPtr.Zero && N.IsDialogMessage(settingsDlg, ref msg)) continue;
                N.TranslateMessage(ref msg);
                N.DispatchMessage(ref msg);
            }
            FreeGdi();
            GC.KeepAlive(mutex);
            return 0;
        }

        static IntPtr MainWndProc(IntPtr h, uint m, IntPtr w, IntPtr l)
        {
            switch (m)
            {
                case 0x0113: // WM_TIMER
                    if ((long)w == TimerUpdate) SafeTick();
                    else if ((long)w == TimerTrim) { N.KillTimer(h, (IntPtr)TimerTrim); TrimMemory(); }
                    return IntPtr.Zero;
                case Shared.WM_APP_SETTINGS:
                    ShowSettings();
                    return IntPtr.Zero;
                case Shared.WM_APP_CLEAN:
                    StartClean(false);
                    SafeTick();
                    return IntPtr.Zero;
                case Shared.WM_APP_CLEANED:
                    OnCleaned((int)(long)w, l != IntPtr.Zero);
                    return IntPtr.Zero;
                case WM_APP_RELANG:
                    if (settingsDlg != IntPtr.Zero && N.IsWindow(settingsDlg))
                    {
                        IntPtr d = SettingsDialog.Rebuild(settingsDlg);
                        if (d != IntPtr.Zero) settingsDlg = d;
                        Preview();
                    }
                    return IntPtr.Zero;
                case Shared.WM_APP_EXIT:
                case 0x0010: // WM_CLOSE
                    ExitApp();
                    return IntPtr.Zero;
                case 0x001A: // WM_SETTINGCHANGE (밝게/어둡게 테마 전환 등)
                case 0x007E: // WM_DISPLAYCHANGE
                case 0x0320: // WM_DWMCOLORIZATIONCOLORCHANGED (강조색 변경)
                    ReadTheme();
                    dirty = true;
                    SafeTick();
                    if (settingsDlg != IntPtr.Zero)
                    {
                        SettingsDialog.RefreshChips(settingsDlg);
                        if (m == 0x007E) SettingsDialog.RefreshMonitors(settingsDlg);   // 모니터를 연결/분리하면 목록도 다시
                    }
                    break;
                case 0x0016: // WM_ENDSESSION
                    if (w != IntPtr.Zero) DestroyBars();
                    return IntPtr.Zero;
                case 0x0002: // WM_DESTROY
                    N.PostQuitMessage(0);
                    return IntPtr.Zero;
            }
            if (m == msgTaskbarCreated && m != 0)
            {
                // 탐색기 재시작 → 새 작업 표시줄에 다시 붙인다
                DestroyBars();
                dirty = true;
                SafeTick();
                return IntPtr.Zero;
            }
            return N.DefWindowProc(h, m, w, l);
        }

        static IntPtr BarWndProc(IntPtr h, uint m, IntPtr w, IntPtr l)
        {
            switch (m)
            {
                case 0x0205: ShowMenu(); return IntPtr.Zero;      // WM_RBUTTONUP
                case 0x007B: return IntPtr.Zero;                   // WM_CONTEXTMENU: 작업 표시줄 메뉴로 넘기지 않음
                case 0x0203:                                       // WM_LBUTTONDBLCLK → 설정
                    N.PostMessage(MainWnd, Shared.WM_APP_SETTINGS, IntPtr.Zero, IntPtr.Zero);
                    return IntPtr.Zero;
                case 0x0021: return (IntPtr)3;                     // WM_MOUSEACTIVATE → MA_NOACTIVATE (포커스 안 뺏음)
            }
            return N.DefWindowProc(h, m, w, l);
        }

        static void SafeTick()
        {
            try { Tick(); } catch { }
        }

        static void Tick()
        {
            IntPtr tb = N.FindWindow("Shell_TrayWnd", null);
            if (tb == IntPtr.Zero) { DestroyBars(); return; }

            // 메모리 사용량 (작업 관리자와 같은 기준: 전체 - 사용 가능)
            var ms = new N.MEMORYSTATUSEX();
            ms.dwLength = (uint)Marshal.SizeOf(typeof(N.MEMORYSTATUSEX));
            if (!N.GlobalMemoryStatusEx(ref ms)) return;
            ulong total = ms.ullTotalPhys;
            ulong used = total > ms.ullAvailPhys ? total - ms.ullAvailPhys : 0;
            int pct = total == 0 ? 0 : (int)((used * 100 + total / 2) / total);
            int usedTenth = (int)((used * 10 + (1UL << 29)) >> 30);   // 0.1 GB 단위
            if (pct != lastPct) { lastPct = pct; dirty = true; }
            CheckAutoClean(pct);

            // 단계(정상/주의/위험)
            int realStage = StageOf(pct), stage = realStage;
            if (previewStage >= 0)
            {
                if (unchecked(Environment.TickCount - previewUntil) < 0) stage = previewStage;
                else previewStage = -1;
            }

            // 메모리 정리 문구는 잠깐만 보여 준다 (그동안은 '평소 숨김'이어도 보인다)
            bool flash = flashText != null && unchecked(Environment.TickCount - flashUntil) < 0;
            if (!flash && flashText != null) { flashText = null; dirty = true; }

            // '기준을 넘었을 때만 표시': 평소엔 숨김 (설정 창이 열려 있는 동안은 흐리게 보여 줌)
            bool hide = false, dim = false;
            if (Cur.AlertOnly && Cur.Levels >= 2 && stage == 0 && !flash)
            {
                if (settingsDlg == IntPtr.Zero) hide = true; else dim = true;
            }

            int color = flash ? BaseColor() : StageColor(stage);
            bool soft = (flash || stage == 0) && Cur.BaseMode == Settings.BaseAuto && !DarkTaskbar;
            int colorKey = color | (soft ? 1 << 24 : 0) | (dim ? 1 << 25 : 0);

            int tipKey = usedTenth * 1000 + pct * 10 + realStage;
            if (tipKey != lastTipKey || cleanSerial != lastTipSerial || tipText == null)
            {
                lastTipKey = tipKey;
                lastTipSerial = cleanSerial;
                string level = realStage == 2 ? Lang.T(" · 위험", " · danger") : realStage == 1 ? Lang.T(" · 주의", " · warning") : "";
                tipText = string.Format(Lang.T("메모리 {0:0.0} GB / {1:0.0} GB 사용 중 ({2}%){3}", "Memory: {0:0.0} GB of {1:0.0} GB in use ({2}%){3}"),
                    usedTenth / 10.0, total / 1073741824.0, pct, level);
                if (lastCleanTime != null)
                    tipText += "\n" + Lang.T("마지막 메모리 정리: ", "Last cleanup: ") + lastCleanTime + " · " + Freed(lastFreedMb)
                        + (lastCleanAuto ? Lang.T(" (자동)", " (auto)") : "");
            }

            // 표시할 작업 표시줄(모니터)마다 표시 창을 맞추고 그린다
            FindTargets(tb);
            SyncBars(tb);
            string text = null;   // 실제로 다시 그릴 때만 만든다
            for (int i = 0; i < bars.Count; i++)
                UpdateBar(bars[i], hide, dim, flash, color, soft, colorKey, pct, ref text);
            dirty = false;
        }

        // 설정의 '표시할 모니터'에 맞는 작업 표시줄 목록. 고른 모니터가 없거나 그 모니터에 작업 표시줄이 없으면 주 모니터
        static void FindTargets(IntPtr primary)
        {
            targets.Clear();
            int mode = Cur.Monitor;
            if (mode == Settings.MonAll)
            {
                targets.Add(primary);
                for (IntPtr s = NextSecondary(IntPtr.Zero); s != IntPtr.Zero; s = NextSecondary(s)) targets.Add(s);
                return;
            }
            IntPtr pick = IntPtr.Zero;
            if (mode >= Settings.MonFirst)
            {
                List<Displays.Info> mons = Displays.Refresh();
                int k = mode - Settings.MonFirst;
                if (k < mons.Count)
                {
                    IntPtr hm = mons[k].Handle;
                    if (N.MonitorFromWindow(primary, 2 /*MONITOR_DEFAULTTONEAREST*/) == hm) pick = primary;
                    for (IntPtr s = NextSecondary(IntPtr.Zero); pick == IntPtr.Zero && s != IntPtr.Zero; s = NextSecondary(s))
                        if (N.MonitorFromWindow(s, 2) == hm) pick = s;
                }
            }
            targets.Add(pick != IntPtr.Zero ? pick : primary);
        }

        // 보조 모니터 작업 표시줄 ('모든 디스플레이에 작업 표시줄 표시'가 켜져 있을 때만 있다)
        static IntPtr NextSecondary(IntPtr after)
        {
            IntPtr s = after;
            do s = N.FindWindowEx(IntPtr.Zero, s, "Shell_SecondaryTrayWnd", null);
            while (s != IntPtr.Zero && !N.IsWindowVisible(s));
            return s;
        }

        // 표시 창 목록을 targets 에 맞춘다 (없어진 작업 표시줄의 창은 지우고, 새 작업 표시줄에는 만든다)
        static void SyncBars(IntPtr primary)
        {
            for (int i = bars.Count - 1; i >= 0; i--)
            {
                Bar b = bars[i];
                bool keep = N.IsWindow(b.Wnd) && N.GetParent(b.Wnd) == b.Taskbar;
                if (keep)
                {
                    keep = false;
                    for (int j = 0; j < targets.Count; j++) if (targets[j] == b.Taskbar) { keep = true; break; }
                }
                if (!keep) { DestroyBar(b); bars.RemoveAt(i); }
            }
            for (int j = 0; j < targets.Count; j++)
            {
                bool have = false;
                for (int i = 0; i < bars.Count; i++) if (bars[i].Taskbar == targets[j]) { have = true; break; }
                if (have) continue;
                Bar b = CreateBar(targets[j], targets[j] != primary);
                if (b != null) bars.Add(b);
            }
        }

        static void UpdateBar(Bar b, bool hide, bool dim, bool flash, int color, bool soft, int colorKey, int pct, ref string text)
        {
            if (hide)
            {
                if (!b.Hidden) { N.ShowWindow(b.Wnd, 0 /*SW_HIDE*/); b.Hidden = true; }
                return;
            }
            if (b.Hidden) { b.Hidden = false; b.X = -1; b.Dirty = true; }

            int dpi = (int)N.GetDpiForWindow(b.Taskbar);   // 모니터마다 배율이 다를 수 있다
            if (dpi <= 0) dpi = 96;
            FontInfo fi = EnsureFont(dpi);
            if (fi == null) return;
            if (b.FontId != fi.Id) { b.FontId = fi.Id; b.TextY = int.MinValue; b.Dirty = true; }

            // 위치: 작업 표시줄 클라이언트 좌표. 오른쪽 = 알림 영역(보조 모니터는 시계) 바로 왼쪽, 왼쪽 = 작업 표시줄 왼쪽 끝
            N.RECT tc;
            N.GetClientRect(b.Taskbar, out tc);
            int tbW = tc.Right, tbH = tc.Bottom;
            int padPx = Scale(6, dpi), gap = Scale(2, dpi);
            bool vertical = tbH > tbW, left = Cur.Position == Settings.PosLeft;
            int edge = left ? 0 : AnchorEdge(b, vertical, tbW, tbH, dpi);
            int ox = ScaleS(Cur.OffsetX, dpi), oy = ScaleS(Cur.OffsetY, dpi);
            int textW = fi.MaxTextW;   // 보통은 가장 긴 숫자("RAM 100%") 폭, 정리 문구가 더 길면 잠깐 넓힌다
            if (flash)
            {
                UseFont(fi);
                N.SIZE fs;
                if (N.GetTextExtentPoint32(memDC, flashText, flashText.Length, out fs) && fs.cx > textW) textW = fs.cx;
            }
            int x, y, w, h, textOffsetY;
            if (vertical)   // 세로 작업 표시줄(ExplorerPatcher 등): 왼쪽 = 맨 위
            {
                w = tbW; h = fi.TextHeight + padPx * 2; x = 0;
                y = (left ? 0 : edge - gap - h) + oy;
                textOffsetY = 0;
            }
            else
            {
                w = textW + padPx * 2; h = tbH; y = 0;
                x = (left ? 0 : edge - gap - w) + ox;
                textOffsetY = oy;
            }
            x = Math.Max(0, Math.Min(x, tbW - w));
            y = Math.Max(0, Math.Min(y, tbH - h));
            int layoutKey = (textOffsetY + 1000) * 4 + (left ? 1 : 0) + (vertical ? 2 : 0);
            if (layoutKey != b.LayoutKey) { b.LayoutKey = layoutKey; b.Dirty = true; }

            bool resized = w != b.W || h != b.H;
            bool notTop = N.GetWindow(b.Taskbar, 5 /*GW_CHILD*/) != b.Wnd;   // 작업 표시줄 내용 위에 오도록
            if (resized || x != b.X || y != b.Y || notTop || !N.IsWindowVisible(b.Wnd))
            {
                N.SetWindowPos(b.Wnd, IntPtr.Zero /*HWND_TOP*/, x, y, w, h, 0x0010 /*SWP_NOACTIVATE*/ | 0x0040 /*SWP_SHOWWINDOW*/);
                b.X = x; b.Y = y; b.W = w; b.H = h;
            }

            if (dirty || b.Dirty || resized || colorKey != b.ColorKey)
            {
                if (text == null) text = flash ? flashText : Cur.Text(pct);
                Render(b, fi, text, color, soft, dim, vertical, left, padPx, textOffsetY);
                b.ColorKey = colorKey;
                b.Dirty = false;
                if (text != b.Name) { N.SetWindowText(b.Wnd, text); b.Name = text; }   // 화면 읽기 프로그램용 창 이름
            }
            if (tipText != b.Tip) UpdateTip(b, tipText);
        }

        // 오른쪽 배치의 기준선(이 선 바로 왼쪽, 세로 작업 표시줄이면 바로 위에 붙인다)
        //  주 모니터: 알림 영역(TrayNotifyWnd) / Windows 10 방식 보조 작업 표시줄: 시계 창(ClockButton)
        //  Windows 11 보조 작업 표시줄: 시계가 따로 된 창이 아니라서 시계 폭을 계산한다
        static int AnchorEdge(Bar b, bool vertical, int tbW, int tbH, int dpi)
        {
            IntPtr anchor = N.FindWindowEx(b.Taskbar, IntPtr.Zero, "TrayNotifyWnd", null);
            if (anchor == IntPtr.Zero)
            {
                anchor = N.FindWindowEx(b.Taskbar, IntPtr.Zero, "ClockButton", null);
                if (anchor != IntPtr.Zero && !N.IsWindowVisible(anchor)) anchor = IntPtr.Zero;
            }
            N.RECT r;
            if (anchor != IntPtr.Zero && N.GetWindowRect(anchor, out r) && r.Right > r.Left)
            {
                N.MapWindowPoints(IntPtr.Zero, b.Taskbar, ref r, 2);
                return vertical ? r.Top : r.Left;
            }
            if (vertical) return tbH - Scale(300, dpi);
            return b.Secondary ? tbW - ClockWidth(dpi) : tbW - Scale(300, dpi);
        }

        // Windows 11 작업 표시줄 시계(시간·날짜 두 줄)와 '바탕 화면 보기' 버튼이 차지하는 폭.
        // 주 모니터에서 잰 배치(시계 버튼 = GDI 글자 폭 + 13, 간격 4, 바탕 화면 보기 12 · 100% 기준)에 여유 4를 더한다. 분이 바뀔 때만 다시 잰다.
        static int clockMinute = -1, clockDpi, clockWidth;

        static int ClockWidth(int dpi)
        {
            DateTime now = DateTime.Now;
            int minute = now.Hour * 60 + now.Minute;
            if (minute == clockMinute && dpi == clockDpi) return clockWidth;
            clockMinute = minute;
            clockDpi = dpi;
            int textW = Scale(90, dpi);
            IntPtr f = N.CreateFont(-(9 * dpi + 36) / 72, 0, 0, 0, 400, 0, 0, 0, 1 /*DEFAULT_CHARSET*/, 0, 0, 0, 0, Fonts.Clock);
            if (f != IntPtr.Zero)
            {
                IntPtr old = N.SelectObject(memDC, f);
                string t = now.ToString("t"), d = now.ToString("d");
                N.SIZE st, sd;
                if (N.GetTextExtentPoint32(memDC, t, t.Length, out st) && N.GetTextExtentPoint32(memDC, d, d.Length, out sd))
                    textW = Math.Max(st.cx, sd.cx);
                N.SelectObject(memDC, old);
                N.DeleteObject(f);
            }
            clockWidth = textW + Scale(33, dpi);
            return clockWidth;
        }

        // ---------- 색 ----------
        public static int StageOf(int pct)
        {
            if (Cur.Levels >= 2 && pct >= Cur.DangerAt) return 2;
            if (Cur.Levels >= 3 && pct >= Cur.WarnAt) return 1;
            return 0;
        }

        public static int BaseColor()
        {
            if (Cur.BaseMode == Settings.BaseCustom) return Cur.Color;
            if (Cur.BaseMode == Settings.BaseAccent) return AccentText;
            return Palette.Text(DarkTaskbar);
        }

        public static int WarnColor() { return Cur.WarnAuto ? Palette.Warn(DarkTaskbar) : Cur.WarnColor; }
        public static int DangerColor() { return Cur.DangerAuto ? Palette.Danger(DarkTaskbar) : Cur.DangerColor; }
        static int StageColor(int stage) { return stage == 2 ? DangerColor() : stage == 1 ? WarnColor() : BaseColor(); }

        static void ReadTheme()
        {
            bool dark = true;
            int accentLight = Palette.Rgb(0x00, 0x67, 0xC0), accentDark = Palette.Rgb(0x4C, 0xC2, 0xFF);   // Windows 기본 파랑
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                {
                    object v = k == null ? null : k.GetValue("SystemUsesLightTheme");
                    if (v is int && (int)v != 0) dark = false;
                }
                // AccentPalette = RGBA x 8 (Light3, Light2, Light1, 기본, Dark1, Dark2, Dark3, -)
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Accent"))
                {
                    byte[] p = k == null ? null : k.GetValue("AccentPalette") as byte[];
                    if (p != null && p.Length >= 20)
                    {
                        accentDark = Palette.Rgb(p[4], p[5], p[6]);       // Light2: 어두운 작업 표시줄용
                        accentLight = Palette.Rgb(p[16], p[17], p[18]);   // Dark1: 밝은 작업 표시줄용
                    }
                }
            }
            catch { }
            DarkTaskbar = dark;
            AccentText = dark ? accentDark : accentLight;
        }

        static Bar CreateBar(IntPtr taskbar, bool secondary)
        {
            IntPtr w = N.CreateWindowEx(0x00080000 /*WS_EX_LAYERED*/ | 0x80 /*WS_EX_TOOLWINDOW*/ | 0x08000000 /*WS_EX_NOACTIVATE*/,
                BarClass, Shared.AppName, 0x40000000 /*WS_CHILD*/, 0, 0, 0, 0, taskbar, IntPtr.Zero, Instance, IntPtr.Zero);
            if (w == IntPtr.Zero) return null;
            var b = new Bar();
            b.Taskbar = taskbar;
            b.Wnd = w;
            b.Secondary = secondary;
            AddTool(b);
            return b;
        }

        static void DestroyBar(Bar b)
        {
            RemoveTool(b);
            if (N.IsWindow(b.Wnd)) N.DestroyWindow(b.Wnd);
            if (b.Dib != IntPtr.Zero) { N.DeleteObject(b.Dib); b.Dib = IntPtr.Zero; }
        }

        static void DestroyBars()
        {
            for (int i = bars.Count - 1; i >= 0; i--) DestroyBar(bars[i]);
            bars.Clear();
        }

        // ---------- 그리기: 흰 글자를 그린 뒤 밝기를 알파로 바꿔 원하는 색 + 투명 배경으로 합성 ----------
        // 배율(DPI)별 글꼴. 글꼴·크기·굵게·앞 글자가 바뀌면 모두 다시 만든다
        static FontInfo EnsureFont(int dpi)
        {
            if (!string.Equals(fontName, Cur.FontName) || fontSize != Cur.FontSize || fontBold != Cur.Bold || !string.Equals(fontLabel, Cur.Label))
            {
                ClearFonts();
                fontName = Cur.FontName; fontSize = Cur.FontSize; fontBold = Cur.Bold; fontLabel = Cur.Label;
                sampleText = Cur.Text(100);   // 가장 긴 글자("RAM 100%")로 폭을 고정 → 숫자가 바뀌어도 위치가 흔들리지 않음
                dirty = true;
            }
            FontInfo fi;
            if (fonts.TryGetValue(dpi, out fi)) return fi;
            if (memDC == IntPtr.Zero) memDC = N.CreateCompatibleDC(IntPtr.Zero);
            if (memDC == IntPtr.Zero) return null;
            IntPtr nf = N.CreateFont(-(Cur.FontSize * dpi + 36) / 72, 0, 0, 0, Cur.Bold ? 700 : 400, 0, 0, 0,
                1 /*DEFAULT_CHARSET*/, 0, 0, 4 /*ANTIALIASED_QUALITY*/, 0, Cur.FontName);
            if (nf == IntPtr.Zero) return null;
            fi = new FontInfo();
            fi.Font = nf;
            fi.Id = ++fontSerial;
            UseFont(fi);
            N.TEXTMETRIC tm;
            N.GetTextMetrics(memDC, out tm);
            N.SIZE sz;
            N.GetTextExtentPoint32(memDC, sampleText, sampleText.Length, out sz);
            fi.MaxTextW = sz.cx;
            fi.TextHeight = tm.tmHeight;
            fonts[dpi] = fi;
            return fi;
        }

        static void UseFont(FontInfo fi)
        {
            if (curFont == fi.Font) return;
            IntPtr old = N.SelectObject(memDC, fi.Font);
            if (stockFont == IntPtr.Zero) stockFont = old;
            curFont = fi.Font;
        }

        static void ClearFonts()
        {
            if (memDC != IntPtr.Zero && stockFont != IntPtr.Zero) N.SelectObject(memDC, stockFont);
            curFont = IntPtr.Zero;
            foreach (FontInfo f in fonts.Values) N.DeleteObject(f.Font);
            fonts.Clear();
        }

        static void EnsureDib(Bar b, int w, int h)
        {
            if (b.Dib != IntPtr.Zero && w == b.DibW && h == b.DibH) return;
            if (b.Dib != IntPtr.Zero) { N.DeleteObject(b.Dib); b.Dib = IntPtr.Zero; }
            var bi = new N.BITMAPINFOHEADER();
            bi.biSize = Marshal.SizeOf(typeof(N.BITMAPINFOHEADER));
            bi.biWidth = w; bi.biHeight = -h; bi.biPlanes = 1; bi.biBitCount = 32;
            b.Dib = N.CreateDIBSection(IntPtr.Zero, ref bi, 0, out b.DibBits, IntPtr.Zero, 0);
            if (b.Dib == IntPtr.Zero) return;
            b.DibW = w; b.DibH = h;
            b.TextY = int.MinValue;
        }

        static unsafe void Render(Bar b, FontInfo fi, string text, int color, bool soft, bool dim, bool vertical, bool alignLeft, int padPx, int textOffsetY)
        {
            int w = b.W, h = b.H;
            if (w <= 0 || h <= 0) return;
            EnsureDib(b, w, h);
            if (b.Dib == IntPtr.Zero) return;
            UseFont(fi);
            IntPtr oldBmp = N.SelectObject(memDC, b.Dib);
            uint* p = (uint*)b.DibBits.ToPointer();
            int n = w * h;
            N.SetBkMode(memDC, 1 /*TRANSPARENT*/);
            N.SetTextColor(memDC, 0xFFFFFF);

            // 세로 위치: 글자의 실제 잉크 영역이 가운데 오도록 글꼴·높이마다 한 번 계산
            if (b.TextY == int.MinValue)
            {
                int ty0 = (h - fi.TextHeight) / 2;
                for (int i = 0; i < n; i++) p[i] = 0;
                N.TextOut(memDC, 0, ty0, sampleText, sampleText.Length);
                N.GdiFlush();
                int top = -1, bottom = -1;
                for (int yy = 0; yy < h && top < 0; yy++)
                    for (int xx = 0; xx < w; xx++) if ((p[yy * w + xx] & 0xFFFFFF) != 0) { top = yy; break; }
                for (int yy = h - 1; yy >= 0 && bottom < 0; yy--)
                    for (int xx = 0; xx < w; xx++) if ((p[yy * w + xx] & 0xFFFFFF) != 0) { bottom = yy; break; }
                b.TextY = top < 0 ? ty0 : ty0 + (h - (top + bottom + 1)) / 2;
            }

            for (int i = 0; i < n; i++) p[i] = 0;
            N.SIZE ts;
            N.GetTextExtentPoint32(memDC, text, text.Length, out ts);
            // 오른쪽 배치는 오른쪽 정렬(알림 영역 쪽), 왼쪽 배치는 왼쪽 정렬
            int tx = vertical ? (w - ts.cx) / 2 : alignLeft ? padPx : w - padPx - ts.cx;
            N.TextOut(memDC, tx, b.TextY + textOffsetY, text, text.Length);
            N.GdiFlush();

            uint cr = (uint)(color & 0xFF), cg = (uint)((color >> 8) & 0xFF), cb = (uint)((color >> 16) & 0xFF);
            byte[] lut = AlphaTable(color, soft, dim);
            for (int i = 0; i < n; i++)
            {
                uint px = p[i];
                uint c = px & 0xFF, t = (px >> 8) & 0xFF;
                if (t > c) c = t;
                t = (px >> 16) & 0xFF;
                if (t > c) c = t;
                uint a = lut[c];
                // 배경은 알파 1(눈에 안 보임) → 빈 곳을 눌러도 우클릭 메뉴가 뜨도록
                p[i] = a <= 1 ? 0x01000000u : (a << 24) | ((cr * a / 255) << 16) | ((cg * a / 255) << 8) | (cb * a / 255);
            }

            var size = new N.SIZE();
            size.cx = w; size.cy = h;
            var src = new N.POINT();
            var bf = new N.BLENDFUNCTION();
            bf.SourceConstantAlpha = 255;
            bf.AlphaFormat = 1;   // AC_SRC_ALPHA
            N.UpdateLayeredWindow(b.Wnd, IntPtr.Zero, IntPtr.Zero, ref size, memDC, ref src, 0, ref bf, 2 /*ULW_ALPHA*/);
            N.SelectObject(memDC, oldBmp);
        }

        // 글자 가장자리(커버리지 → 알파) 보정표.
        // GDI 회색조 커버리지를 그대로 쓰면 어두운 글자는 두껍게, 밝은 글자는 가늘게 보이므로 감마 보정을 하고,
        // '자동' 색의 밝은 테마는 Windows 11 작업 표시줄 글자처럼 검정 90% 불투명도로 그린다. dim 은 숨김 미리보기용 흐린 표시.
        static byte[] alphaLut;
        static int alphaLutKey = -1;

        static byte[] AlphaTable(int color, bool soft, bool dim)
        {
            int key = color | (soft ? 1 << 24 : 0) | (dim ? 1 << 25 : 0);
            if (alphaLut != null && key == alphaLutKey) return alphaLut;
            double luma = 0.299 * (color & 0xFF) + 0.587 * ((color >> 8) & 0xFF) + 0.114 * ((color >> 16) & 0xFF);
            bool dark = luma < 128;
            double opacity = (soft ? 228 / 255.0 : 1.0) * (dim ? 0.35 : 1.0);
            const double InvGamma = 1 / 1.6;
            var lut = new byte[256];
            for (int c = 1; c < 256; c++)
            {
                double a = c / 255.0;
                a = dark ? 1 - Math.Pow(1 - a, InvGamma) : Math.Pow(a, InvGamma);
                lut[c] = (byte)Math.Round(a * opacity * 255);
            }
            alphaLut = lut;
            alphaLutKey = key;
            return lut;
        }

        static void FreeGdi()
        {
            for (int i = 0; i < bars.Count; i++)
                if (bars[i].Dib != IntPtr.Zero) { N.DeleteObject(bars[i].Dib); bars[i].Dib = IntPtr.Zero; }
            if (memDC == IntPtr.Zero) return;
            ClearFonts();
            N.DeleteDC(memDC);
            memDC = IntPtr.Zero;
        }

        // ---------- 툴팁 (마우스를 올리면 GB 단위 상세): 툴팁 창 하나에 표시 창마다 항목을 하나씩 ----------
        static void AddTool(Bar b)
        {
            if (tipWnd == IntPtr.Zero)
            {
                const int CW = unchecked((int)0x80000000);
                tipWnd = N.CreateWindowEx(0x8 /*WS_EX_TOPMOST*/, "tooltips_class32", null,
                    unchecked((int)0x80000003) /*WS_POPUP | TTS_ALWAYSTIP | TTS_NOPREFIX*/, CW, CW, CW, CW, MainWnd, IntPtr.Zero, Instance, IntPtr.Zero);
                if (tipWnd == IntPtr.Zero) return;
                N.SendMessage(tipWnd, 0x0418 /*TTM_SETMAXTIPWIDTH*/, IntPtr.Zero, (IntPtr)600);
            }
            N.TOOLINFO ti = ToolInfo(b.Wnd, "");
            N.SendMessage(tipWnd, 0x0432 /*TTM_ADDTOOLW*/, IntPtr.Zero, ref ti);
            b.Tip = "";
        }

        static void RemoveTool(Bar b)
        {
            if (tipWnd == IntPtr.Zero) return;
            N.TOOLINFO ti = ToolInfo(b.Wnd, null);
            N.SendMessage(tipWnd, 0x0433 /*TTM_DELTOOLW*/, IntPtr.Zero, ref ti);
        }

        static N.TOOLINFO ToolInfo(IntPtr wnd, string text)
        {
            var ti = new N.TOOLINFO();
            ti.cbSize = Marshal.SizeOf(typeof(N.TOOLINFO));
            ti.uFlags = 0x0001 /*TTF_IDISHWND*/ | 0x0010 /*TTF_SUBCLASS*/;
            ti.hwnd = wnd;
            ti.uId = wnd;
            ti.lpszText = text;
            return ti;
        }

        static void UpdateTip(Bar b, string s)
        {
            if (tipWnd == IntPtr.Zero) return;
            N.TOOLINFO ti = ToolInfo(b.Wnd, s);
            N.SendMessage(tipWnd, 0x0439 /*TTM_UPDATETIPTEXTW*/, IntPtr.Zero, ref ti);
            b.Tip = s;
        }

        // ---------- 우클릭 메뉴 ----------
        static void ShowMenu()
        {
            IntPtr menu = N.CreatePopupMenu();
            if (Saved.CleanMenu)
            {
                N.AppendMenu(menu, MemClean.Running ? 0x0001u /*MF_GRAYED*/ : 0u, (IntPtr)3, Lang.T("메모리 정리(&M)", "&Free up memory"));
                N.AppendMenu(menu, 0x0800 /*MF_SEPARATOR*/, IntPtr.Zero, null);
            }
            N.AppendMenu(menu, 0, (IntPtr)1, Lang.T("설정(&S)...", "&Settings..."));
            N.AppendMenu(menu, 0x0800 /*MF_SEPARATOR*/, IntPtr.Zero, null);
            N.AppendMenu(menu, 0, (IntPtr)2, Lang.T("종료(&X)", "E&xit"));
            N.POINT pt;
            N.GetCursorPos(out pt);
            uint flags = 0x0100 /*TPM_RETURNCMD*/ | 0x0002 /*TPM_RIGHTBUTTON*/ | 0x0008 /*TPM_RIGHTALIGN*/;
            if (pt.Y > N.GetSystemMetrics(1 /*SM_CYSCREEN*/) / 2) flags |= 0x0020; // TPM_BOTTOMALIGN
            IntPtr prev = N.GetForegroundWindow();
            N.SetForegroundWindow(MainWnd);
            int cmd = N.TrackPopupMenuEx(menu, flags, pt.X, pt.Y, MainWnd, IntPtr.Zero);
            N.PostMessage(MainWnd, 0 /*WM_NULL*/, IntPtr.Zero, IntPtr.Zero);
            N.DestroyMenu(menu);
            if (cmd == 1) N.PostMessage(MainWnd, Shared.WM_APP_SETTINGS, IntPtr.Zero, IntPtr.Zero);
            else if (cmd == 2) N.PostMessage(MainWnd, Shared.WM_APP_EXIT, IntPtr.Zero, IntPtr.Zero);
            else
            {
                if (prev != IntPtr.Zero && prev != MainWnd && N.IsWindow(prev)) N.SetForegroundWindow(prev); // 쓰던 창으로 포커스 복귀
                if (cmd == 3) { StartClean(false); SafeTick(); }
            }
        }

        // ---------- 메모리 정리 ----------
        static void StartClean(bool auto)
        {
            if (!MemClean.Start(MainWnd, auto)) return;
            lastCleanAt = Environment.TickCount;
            cleanedOnce = true;
            ShowFlash(auto ? Lang.T("자동 정리 중", "Auto cleaning…") : Lang.T("정리 중", "Cleaning…"), 30000);
        }

        static void OnCleaned(int freedMb, bool auto)
        {
            ShowFlash(freedMb > 0 ? Freed(freedMb) : Lang.T("정리 완료", "Done"), FlashMs);
            lastFreedMb = freedMb;
            lastCleanAuto = auto;
            lastCleanTime = DateTime.Now.ToString("HH:mm");
            cleanSerial++;
            SafeTick();
            ScheduleTrim(FlashMs + 1000);   // 이 프로그램 자신은 문구가 사라진 뒤에 정리
        }

        // "1.9GB 확보" / "1.9 GB freed"
        static string Freed(int mb)
        {
            string sp = Lang.Ko ? "" : " ";
            string amount = mb >= 1000 ? (mb / 1024.0).ToString("0.0") + sp + "GB" : mb + sp + "MB";
            return Lang.T(amount + " 확보", amount + " freed");
        }

        static void ShowFlash(string text, int ms)
        {
            flashText = text;
            flashUntil = Environment.TickCount + ms;
            dirty = true;
        }

        // 자동 정리: 사용량이 위험 기준을 10초 넘게 계속 넘으면 실행. 한 번 정리하면(직접 정리 포함) 30분 동안은 다시 하지 않는다
        static void CheckAutoClean(int pct)
        {
            if (!Saved.AutoClean || Saved.Levels < 2 || pct < Saved.DangerAt) { overDanger = false; return; }
            int now = Environment.TickCount;
            if (!overDanger) { overDanger = true; overSince = now; return; }
            if (unchecked(now - overSince) < AutoCleanAfterMs || MemClean.Running) return;
            if (cleanedOnce && unchecked(now - lastCleanAt) < AutoCleanGapMs) return;
            StartClean(true);
        }

        // ---------- 공용 ----------
        public static void ShowSettings()
        {
            if (settingsDlg == IntPtr.Zero || !N.IsWindow(settingsDlg)) settingsDlg = SettingsDialog.Create();
            if (settingsDlg == IntPtr.Zero) return;
            N.ShowWindow(settingsDlg, 9 /*SW_RESTORE*/);
            N.SetForegroundWindow(settingsDlg);
            Preview();   // '기준을 넘었을 때만 표시'로 숨겨져 있어도 설정 중에는 흐리게 보여 줌
        }

        public static void OnSettingsClosed()
        {
            settingsDlg = IntPtr.Zero;
            Preview();
            ScheduleTrim(2000);
        }

        public static void Preview()
        {
            dirty = true;
            SafeTick();
        }

        // 언어가 바뀌면 툴팁을 새 언어로 다시 만든다
        public static void OnLanguageChanged()
        {
            tipText = null;
            Preview();
        }

        // 설정 창을 새 언어로 다시 만든다. 콤보 상자 알림을 처리하는 도중에 창을 지우지 않도록 메시지로 미룬다
        public static void RequestRelang()
        {
            N.PostMessage(MainWnd, WM_APP_RELANG, IntPtr.Zero, IntPtr.Zero);
        }

        // 고른 단계의 색을 2.5초 동안 실제 작업 표시줄에 보여 준다
        public static void PreviewStage(int stage)
        {
            previewStage = stage;
            previewUntil = Environment.TickCount + 2500;
            Preview();
        }

        public static void EndPreview()
        {
            previewStage = -1;
            Preview();
        }

        public static void RequestExit()
        {
            N.PostMessage(MainWnd, Shared.WM_APP_EXIT, IntPtr.Zero, IntPtr.Zero);
        }

        static void ExitApp()
        {
            if (MainWnd == IntPtr.Zero) return;
            if (settingsDlg != IntPtr.Zero) { IntPtr d = settingsDlg; settingsDlg = IntPtr.Zero; N.DestroyWindow(d); }
            N.KillTimer(MainWnd, (IntPtr)TimerUpdate);
            N.KillTimer(MainWnd, (IntPtr)TimerTrim);
            DestroyBars();
            IntPtr mw = MainWnd;
            MainWnd = IntPtr.Zero;
            N.DestroyWindow(mw);
        }

        static void ScheduleTrim(uint ms)
        {
            if (MainWnd != IntPtr.Zero) N.SetTimer(MainWnd, (IntPtr)TimerTrim, ms, IntPtr.Zero);
        }

        // 시작/설정 창을 닫은 뒤 쓰지 않는 메모리를 OS 에 돌려준다
        static void TrimMemory()
        {
            try
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
                N.SetProcessWorkingSetSize(N.GetCurrentProcess(), (IntPtr)(-1), (IntPtr)(-1));
            }
            catch { }
        }

        static int Scale(int v, int dpi) { return (v * dpi + 48) / 96; }
        static int ScaleS(int v, int dpi) { return (int)Math.Round(v * dpi / 96.0); }
    }

    // ---------- 연결된 모니터 (왼쪽 → 오른쪽, 같으면 위 → 아래 순) ----------
    static class Displays
    {
        public struct Info { public IntPtr Handle; public N.RECT Rect; public bool Primary; }

        static readonly List<Info> list = new List<Info>(4);
        static readonly N.MonitorEnumProc proc = OnMonitor;

        public static List<Info> Refresh()
        {
            list.Clear();
            N.EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, proc, IntPtr.Zero);
            for (int i = 1; i < list.Count; i++)   // 몇 대뿐이라 삽입 정렬
            {
                Info v = list[i];
                int j = i - 1;
                while (j >= 0 && (list[j].Rect.Left > v.Rect.Left || (list[j].Rect.Left == v.Rect.Left && list[j].Rect.Top > v.Rect.Top)))
                {
                    list[j + 1] = list[j];
                    j--;
                }
                list[j + 1] = v;
            }
            return list;
        }

        static bool OnMonitor(IntPtr monitor, IntPtr dc, ref N.RECT rect, IntPtr data)
        {
            var mi = new N.MONITORINFO();
            mi.cbSize = Marshal.SizeOf(typeof(N.MONITORINFO));
            if (N.GetMonitorInfo(monitor, ref mi))
            {
                var v = new Info();
                v.Handle = monitor;
                v.Rect = mi.rcMonitor;
                v.Primary = (mi.dwFlags & 1) != 0;   // MONITORINFOF_PRIMARY
                list.Add(v);
            }
            return true;
        }

        // 설정 창 목록에 보일 이름: 나란히 놓인 2~3대는 왼쪽/가운데/오른쪽, 그 밖에는 번호(왼쪽부터)
        public static string Label(List<Info> mons, int k)
        {
            int n = mons.Count;
            bool sideBySide = true;
            for (int i = 1; i < n; i++) if (mons[i].Rect.Left < mons[i - 1].Rect.Right) sideBySide = false;
            string name;
            string left = Lang.T("왼쪽 모니터", "Left monitor"), right = Lang.T("오른쪽 모니터", "Right monitor");
            if (sideBySide && n == 2) name = k == 0 ? left : right;
            else if (sideBySide && n == 3) name = k == 0 ? left : k == 1 ? Lang.T("가운데 모니터", "Middle monitor") : right;
            else name = n == 1 ? Lang.T("모니터 1", "Monitor 1") : Lang.T("모니터 ", "Monitor ") + (k + 1) + Lang.T(" (왼쪽부터)", " (from left)");
            N.RECT r = mons[k].Rect;
            return name + " · " + (r.Right - r.Left) + "×" + (r.Bottom - r.Top) + (mons[k].Primary ? Lang.T(" · 주 모니터", " · main") : "");
        }
    }

    // ---------- 메모리 정리 ----------
    // 내 계정으로 실행 중인 프로그램들의 작업 집합(지금 RAM 에 올라와 있는 부분)을 비운다. Microsoft PC 관리자의 '부스트'와 같은 방식.
    //  - 관리자 권한을 쓰지 않으므로 시스템·백신·관리자 권한 프로그램은 Windows 가 막아서 건드리지 못한다.
    //  - 작업 표시줄·시작 메뉴·입력기(한글) 같은 Windows 화면 프로그램은 버벅이지 않도록 건너뛴다.
    //  - 자동 정리일 때는 지금 쓰고 있는 창의 프로그램도 건너뛴다.
    //  - 비운 메모리는 그 프로그램이 다시 쓰면 돌아오므로 효과는 잠깐이다.
    // 작업 표시줄이 멈추지 않도록 별도 스레드에서 돌리고, 끝나면 WM_APP_CLEANED 로 알린다.
    static class MemClean
    {
        static readonly string[] SkipNames =
        {
            "explorer.exe", "dwm.exe", "sihost.exe", "ctfmon.exe", "TextInputHost.exe", "StartMenuExperienceHost.exe",
            "ShellExperienceHost.exe", "SearchHost.exe", "SearchApp.exe"
        };
        static volatile bool running;

        public static bool Running { get { return running; } }

        public static bool Start(IntPtr notify, bool auto)
        {
            if (running) return false;
            running = true;
            uint skipPid = 0;
            string skipPath = null;
            if (auto)
            {
                // 지금 쓰고 있는 창의 프로그램은 (같은 실행 파일의 프로세스까지 모두) 건드리지 않는다
                IntPtr fg = N.GetForegroundWindow();
                if (fg != IntPtr.Zero && N.GetWindowThreadProcessId(fg, out skipPid) != 0) skipPath = ImagePath(skipPid);
            }
            var t = new Thread(() => Work(notify, auto, skipPid, skipPath));
            t.IsBackground = true;
            t.Priority = ThreadPriority.BelowNormal;
            t.Start();
            return true;
        }

        static void Work(IntPtr notify, bool auto, uint skipPid, string skipPath)
        {
            long freedMb = 0;
            try
            {
                ulong before = Available();
                uint self = N.GetCurrentProcessId();
                var pids = new uint[4096];
                uint bytes;
                if (N.K32EnumProcesses(pids, (uint)(pids.Length * 4), out bytes))
                {
                    var name = new StringBuilder(520);
                    int count = (int)Math.Min(bytes / 4, (uint)pids.Length);
                    for (int i = 0; i < count; i++)
                    {
                        uint pid = pids[i];
                        if (pid <= 4 || pid == self || pid == skipPid) continue;
                        IntPtr h = N.OpenProcess(0x0100 /*PROCESS_SET_QUOTA*/ | 0x1000 /*PROCESS_QUERY_LIMITED_INFORMATION*/, false, pid);
                        if (h == IntPtr.Zero) continue;   // 시스템·관리자 권한 프로그램
                        try
                        {
                            string path = ImagePath(h, name);
                            if (path != null && (IsSkipped(path) || string.Equals(path, skipPath, StringComparison.OrdinalIgnoreCase))) continue;
                            N.K32EmptyWorkingSet(h);
                        }
                        finally { N.CloseHandle(h); }
                    }
                }
                // 비운 메모리는 몇 초에 걸쳐 '사용 가능'으로 넘어간다 → 늘어나는 동안(최대 6초) 지켜보고 가장 많이 늘었을 때로 잰다
                ulong best = Available();
                for (int waited = 0, still = 0; waited < 6000 && still < 3; waited += 500)
                {
                    Thread.Sleep(500);
                    ulong now = Available();
                    if (now > best + (16UL << 20)) still = 0; else still++;
                    if (now > best) best = now;
                }
                if (best > before) freedMb = (long)((best - before) >> 20);
            }
            catch { }
            running = false;
            N.PostMessage(notify, Shared.WM_APP_CLEANED, (IntPtr)freedMb, (IntPtr)(auto ? 1 : 0));
        }

        static string ImagePath(uint pid)
        {
            IntPtr h = N.OpenProcess(0x1000 /*PROCESS_QUERY_LIMITED_INFORMATION*/, false, pid);
            if (h == IntPtr.Zero) return null;
            try { return ImagePath(h, new StringBuilder(520)); }
            finally { N.CloseHandle(h); }
        }

        static string ImagePath(IntPtr process, StringBuilder buf)
        {
            buf.Length = 0;
            int len = buf.Capacity;
            return N.QueryFullProcessImageName(process, 0, buf, ref len) ? buf.ToString() : null;
        }

        static bool IsSkipped(string path)
        {
            string file = path.Substring(path.LastIndexOf('\\') + 1);
            foreach (string s in SkipNames)
                if (string.Equals(file, s, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        static ulong Available()
        {
            var ms = new N.MEMORYSTATUSEX();
            ms.dwLength = (uint)Marshal.SizeOf(typeof(N.MEMORYSTATUSEX));
            return N.GlobalMemoryStatusEx(ref ms) ? ms.ullAvailPhys : 0;
        }
    }

    // ---------- 설정 창 ----------
    static class SettingsDialog
    {
        const int IDOK = 1, IDCANCEL = 2;
        const int IDC_FONT = 101, IDC_SIZE = 102, IDC_SPIN = 103, IDC_BOLD = 104, IDC_STARTUP = 108, IDC_EXIT = 109,
                  IDC_LEVELS = 110, IDC_BASECHIP = 111, IDC_BASEMODE = 112,
                  IDC_WARNLBL = 113, IDC_WARNAT = 114, IDC_WARNUNIT = 115, IDC_WARNCHIP = 116, IDC_WARNAUTO = 117,
                  IDC_DANGERLBL = 118, IDC_DANGERAT = 119, IDC_DANGERUNIT = 120, IDC_DANGERCHIP = 124, IDC_DANGERAUTO = 125,
                  IDC_PRESET = 130,          // 130, 131, 132
                  IDC_HINT1 = 140, IDC_HINT2 = 141, IDC_HINT3 = 142,
                  IDC_LABEL = 150, IDC_POS = 151, IDC_OFFX = 152, IDC_OFFXSPIN = 153, IDC_OFFY = 154, IDC_OFFYSPIN = 155,
                  IDC_ALERTONLY = 156, IDC_CLEANMENU = 157, IDC_AUTOCLEAN = 158, IDC_MONITOR = 159, IDC_LANG = 160;
        const uint CB_RESETCONTENT = 0x014B;
        const uint CB_ADDSTRING = 0x0143, CB_GETCURSEL = 0x0147, CB_GETLBTEXT = 0x0148, CB_GETLBTEXTLEN = 0x0149,
                   CB_SETCURSEL = 0x014E, CB_FINDSTRINGEXACT = 0x0158, BM_GETIMAGE = 0x00F6, BM_SETIMAGE = 0x00F7,
                   UDM_SETRANGE32 = 0x046F, UDM_SETPOS32 = 0x0471, EM_LIMITTEXT = 0x00C5;

        // 목록 문구 (한국어 / English). 순서가 설정값이므로 두 언어의 순서는 같아야 한다
        static readonly string[] PresetKo = { "심플", "또렷하게", "강조색" }, PresetEn = { "Simple", "Crisp", "Accent" };
        static readonly string[] PresetTipKo =
        {
            "작업 표시줄 시계와 같은 글꼴과 색 · 90% 이상이면 연한 빨강",
            "조금 크고 굵은 글씨 · 80% 이상 주황, 90% 이상 연한 빨강",
            "Windows 강조색 글씨 · 80% 이상 주황, 90% 이상 연한 빨강"
        };
        static readonly string[] PresetTipEn =
        {
            "Same font and color as the taskbar clock · light red at 90%+",
            "Slightly larger, bolder text · orange at 80%+, light red at 90%+",
            "Text in your Windows accent color · orange at 80%+, light red at 90%+"
        };
        static readonly string[] PosKo = { "오른쪽 (알림 옆)", "왼쪽 끝" }, PosEn = { "Right (next to tray)", "Far left" };
        static readonly string[] LevelKo = { "단일 색 (변화 없음)", "2단계 · 위험만", "3단계 · 주의 + 위험" },
                                 LevelEn = { "Single color (no change)", "2 levels · danger only", "3 levels · warning + danger" };
        static readonly string[] BaseKo = { "자동 (검정/흰색)", "Windows 강조색", "직접 선택" },
                                 BaseEn = { "Auto (black/white)", "Windows accent color", "Custom" };
        static readonly string[] PctKo = { "70%", "75%", "80% · 높음", "85%", "90% · 과다", "95%" },
                                 PctEn = { "70%", "75%", "80% · high", "85%", "90% · very high", "95%" };

        static string[] L(string[] ko, string[] en) { return Lang.Ko ? ko : en; }
        static string[] PctItems { get { return L(PctKo, PctEn); } }

        static readonly N.WndProc proc = DlgProc;
        static readonly N.EnumFontProc fontProc = OnFont;
        static Dictionary<string, bool> fontSet;
        static IntPtr bigIcon, smallIcon;
        static bool loading, rebuilding;
        static int pendingStartup = -1;   // 언어를 바꿔 창을 다시 만들 때 '시작 시 자동 실행' 체크 상태를 넘겨받는다 (-1: 레지스트리에서 읽음)
        // 색 선택 창의 '사용자 지정 색' 기본값 (COLORREF)
        static readonly int[] customColors =
        {
            0xFFFFFF, 0x000000, 0xD0D0D0, 0x808080, 0x005EC2, 0x54B4FF, 0x4D48E5, 0x8080FF,
            0x53C800, 0xFFB000, 0xC06700, 0xF755A8, 0xB469FF, 0x00D7FF, 0xFFFFFF, 0xFFFFFF
        };

        public static IntPtr Create()
        {
            const uint List = 0x00210003;        // CBS_DROPDOWNLIST | WS_VSCROLL | WS_TABSTOP
            const uint SortedList = 0x00210103;  // + CBS_SORT
            const uint EditCombo = 0x00210042;   // CBS_DROPDOWN | CBS_AUTOHSCROLL | WS_VSCROLL | WS_TABSTOP
            const uint Check = 0x00010003;       // BS_AUTOCHECKBOX | WS_TABSTOP
            const uint Push = 0x00010000;        // BS_PUSHBUTTON | WS_TABSTOP
            const uint Chip = 0x00010080;        // BS_PUSHBUTTON | BS_BITMAP | WS_TABSTOP (색 견본 버튼)
            const uint Line = 0x10;              // SS_ETCHEDHORZ
            const uint Right = 0x2;              // SS_RIGHT
            const uint NumEdit = 0x00012080;     // ES_NUMBER | ES_AUTOHSCROLL | WS_TABSTOP
            const uint TextEdit = 0x00010080;    // ES_AUTOHSCROLL | WS_TABSTOP
            const uint Spin = 0xB6;              // UDS_SETBUDDYINT | ALIGNRIGHT | AUTOBUDDY | ARROWKEYS | NOTHOUSANDS
            const uint Edge = 0x200;             // WS_EX_CLIENTEDGE
            var t = new DlgTemplate(Shared.AppName + Lang.T(" 설정", " Settings"),
                0x80C808C0 /*WS_POPUP|WS_CAPTION|WS_SYSMENU|DS_MODALFRAME|DS_SETFONT|DS_CENTER*/, 0x00040000 /*WS_EX_APPWINDOW*/,
                270, 346, "Segoe UI", 9);

            // 추천 스타일 · 언어 (언어 목록은 탭 순서상 추천 스타일 다음)
            t.Add(0x82, Lang.T("추천 스타일 (누르면 바로 적용)", "Presets (click to apply)"), -1, 0, 0, 10, 8, 136, 9);
            string[] presets = L(PresetKo, PresetEn);
            for (int i = 0; i < 3; i++) t.Add(0x80, presets[i], IDC_PRESET + i, Push, 0, (short)(10 + i * 85), 22, 80, 16);
            t.Add(0x82, Lang.T("언어", "Language"), -1, Right, 0, 148, 8, 48, 9);
            t.Add(0x85, "", IDC_LANG, List, 0, 200, 6, 60, 100);
            t.Add(0x82, "", -1, Line, 0, 10, 43, 250, 1);

            // 글자
            t.Add(0x82, Lang.T("글꼴", "Font"), -1, 0, 0, 10, 52, 50, 9);
            t.Add(0x85, "", IDC_FONT, SortedList, 0, 62, 50, 198, 160);
            t.Add(0x82, Lang.T("글자 크기", "Size"), -1, 0, 0, 10, 71, 50, 9);
            t.Add(0x81, "", IDC_SIZE, NumEdit, Edge, 62, 69, 40, 13);
            t.Add("msctls_updown32", "", IDC_SPIN, Spin, 0, 0, 0, 10, 13);
            t.Add(0x82, "pt", -1, 0, 0, 105, 71, 14, 9);
            t.Add(0x80, Lang.T("굵게", "Bold"), IDC_BOLD, Check, 0, 128, 70, 60, 11);
            t.Add(0x82, Lang.T("앞 글자", "Prefix"), -1, 0, 0, 10, 90, 50, 9);
            t.Add(0x81, "", IDC_LABEL, TextEdit, Edge, 62, 88, 56, 13);
            t.Add(0x82, Lang.T("비우면 숫자만 표시 (예: 77%)", "Leave empty for number only (e.g. 77%)"), IDC_HINT3, 0, 0, 124, 90, 136, 9);
            // 위치
            t.Add(0x82, Lang.T("위치", "Position"), -1, 0, 0, 10, 109, 50, 9);
            t.Add(0x85, "", IDC_POS, List, 0, 62, 107, 80, 100);
            t.Add(0x82, Lang.T("가로", "X"), -1, Right, 0, 145, 109, 17, 9);
            t.Add(0x81, "", IDC_OFFX, TextEdit, Edge, 164, 107, 34, 13);
            t.Add("msctls_updown32", "", IDC_OFFXSPIN, Spin, 0, 0, 0, 10, 13);
            t.Add(0x82, Lang.T("세로", "Y"), -1, Right, 0, 203, 109, 17, 9);
            t.Add(0x81, "", IDC_OFFY, TextEdit, Edge, 222, 107, 34, 13);
            t.Add("msctls_updown32", "", IDC_OFFYSPIN, Spin, 0, 0, 0, 10, 13);
            t.Add(0x82, Lang.T("모니터", "Monitor"), -1, 0, 0, 10, 128, 50, 9);
            t.Add(0x85, "", IDC_MONITOR, List, 0, 62, 126, 198, 140);
            t.Add(0x82, "", -1, Line, 0, 10, 145, 250, 1);

            // 색
            t.Add(0x82, Lang.T("색상 방식", "Color mode"), -1, 0, 0, 10, 154, 50, 9);
            t.Add(0x85, "", IDC_LEVELS, List, 0, 62, 152, 130, 100);
            t.Add(0x82, Lang.T("기본 색", "Base color"), -1, 0, 0, 10, 173, 50, 9);
            t.Add(0x80, "", IDC_BASECHIP, Chip, 0, 62, 170, 32, 15);
            t.Add(0x85, "", IDC_BASEMODE, List, 0, 99, 171, 100, 100);
            t.Add(0x82, Lang.T("주의", "Warning"), IDC_WARNLBL, 0, 0, 10, 192, 50, 9);
            t.Add(0x85, "", IDC_WARNAT, EditCombo, 0, 62, 190, 80, 120);
            t.Add(0x82, Lang.T("이상", "or more"), IDC_WARNUNIT, 0, 0, 145, 192, 34, 9);
            t.Add(0x80, "", IDC_WARNCHIP, Chip, 0, 181, 189, 32, 15);
            t.Add(0x80, Lang.T("자동", "Auto"), IDC_WARNAUTO, Check, 0, 218, 191, 42, 11);
            t.Add(0x82, Lang.T("위험", "Danger"), IDC_DANGERLBL, 0, 0, 10, 211, 50, 9);
            t.Add(0x85, "", IDC_DANGERAT, EditCombo, 0, 62, 209, 80, 120);
            t.Add(0x82, Lang.T("이상", "or more"), IDC_DANGERUNIT, 0, 0, 145, 211, 34, 9);
            t.Add(0x80, "", IDC_DANGERCHIP, Chip, 0, 181, 208, 32, 15);
            t.Add(0x80, Lang.T("자동", "Auto"), IDC_DANGERAUTO, Check, 0, 218, 210, 42, 11);
            t.Add(0x80, Lang.T("기준을 넘었을 때만 표시 (평소에는 숨김)", "Show only above the threshold (hidden otherwise)"),
                IDC_ALERTONLY, Check, 0, 10, 227, 250, 11);
            t.Add(0x82, Lang.T("추천 기준: 80% 이상은 높음(주의), 90% 이상은 과다 사용(위험)", "Recommended: 80%+ is high (warning), 90%+ is very high (danger)"),
                IDC_HINT1, 0, 0, 10, 241, 250, 9);
            t.Add(0x82, "", -1, Line, 0, 10, 256, 250, 1);

            // 메모리 정리 · 실행
            t.Add(0x80, Lang.T("우클릭 메뉴에 '메모리 정리' 넣기", "Add 'Free up memory' to the right-click menu"), IDC_CLEANMENU, Check, 0, 10, 263, 250, 11);
            t.Add(0x80, Lang.T("위험 기준을 넘으면 자동으로 메모리 정리 (30분에 한 번까지)", "Automatically free up memory above the danger level"),
                IDC_AUTOCLEAN, Check, 0, 10, 277, 250, 11);
            t.Add(0x80, Lang.T("Windows 시작 시 자동 실행", "Start with Windows"), IDC_STARTUP, Check, 0, 10, 291, 250, 11);
            t.Add(0x82, Lang.T("창을 닫아도 작업 표시줄 표시는 계속됩니다.", "Closing this window keeps the taskbar display running."), IDC_HINT2, 0, 0, 10, 306, 250, 9);
            t.Add(0x80, Lang.T("프로그램 종료", "Exit program"), IDC_EXIT, Push, 0, 10, 323, 64, 15);
            t.Add(0x80, Lang.T("저장", "Save"), IDOK, 0x00010001 /*BS_DEFPUSHBUTTON|WS_TABSTOP*/, 0, 156, 323, 50, 15);
            t.Add(0x80, Lang.T("취소", "Cancel"), IDCANCEL, Push, 0, 210, 323, 50, 15);
            return t.CreateModeless(App.Instance, proc);
        }

        // 언어를 바꾸면 같은 자리에 새 언어로 창을 다시 만든다. 고치던 값은 App.Cur 에 그대로 있으므로 이어서 보인다
        public static IntPtr Rebuild(IntPtr old)
        {
            N.RECT r;
            N.GetWindowRect(old, out r);
            pendingStartup = IsChecked(old, IDC_STARTUP) ? 1 : 0;
            IntPtr dlg = Create();
            pendingStartup = -1;
            if (dlg == IntPtr.Zero) return IntPtr.Zero;
            N.SetWindowPos(dlg, IntPtr.Zero, r.Left, r.Top, 0, 0, 0x0001 /*SWP_NOSIZE*/ | 0x0004 /*SWP_NOZORDER*/ | 0x0010 /*SWP_NOACTIVATE*/);
            N.ShowWindow(dlg, 5 /*SW_SHOW*/);
            N.SetForegroundWindow(dlg);
            N.SendMessage(dlg, 0x0028 /*WM_NEXTDLGCTL*/, N.GetDlgItem(dlg, IDC_LANG), (IntPtr)1);   // 언어 목록에 포커스
            rebuilding = true;
            N.DestroyWindow(old);
            rebuilding = false;
            return dlg;
        }

        static IntPtr DlgProc(IntPtr h, uint m, IntPtr w, IntPtr l)
        {
            switch (m)
            {
                case 0x0110: // WM_INITDIALOG
                    Init(h);
                    return (IntPtr)1;
                case 0x0111: // WM_COMMAND
                    OnCommand(h, N.LoWord(w), N.HiWord(w));
                    return (IntPtr)1;
                case 0x0138: // WM_CTLCOLORSTATIC → 안내 문구는 회색
                    {
                        int id = N.GetDlgCtrlID(l);
                        if (id == IDC_HINT1 || id == IDC_HINT2 || id == IDC_HINT3)
                        {
                            N.SetTextColor(w, Palette.Hint);
                            N.SetBkMode(w, 1);
                            return N.GetSysColorBrush(15 /*COLOR_BTNFACE*/);
                        }
                        break;
                    }
                case 0x0010: // WM_CLOSE (X 버튼) = 취소
                    Close(h, false);
                    return (IntPtr)1;
                case 0x0002: // WM_DESTROY
                    foreach (int id in new[] { IDC_BASECHIP, IDC_WARNCHIP, IDC_DANGERCHIP })
                    {
                        IntPtr bmp = N.SendDlgItemMessage(h, id, BM_GETIMAGE, IntPtr.Zero, IntPtr.Zero);
                        if (bmp != IntPtr.Zero) N.DeleteObject(bmp);
                    }
                    if (!rebuilding) App.OnSettingsClosed();   // 언어 변경으로 다시 만드는 중이면 창은 계속 열려 있는 것
                    break;
            }
            return IntPtr.Zero;
        }

        static void Init(IntPtr h)
        {
            loading = true;
            if (bigIcon == IntPtr.Zero) N.ExtractIconEx(App.ExePath, 0, out bigIcon, out smallIcon, 1);
            N.SendMessage(h, 0x0080 /*WM_SETICON*/, (IntPtr)1, bigIcon);
            N.SendMessage(h, 0x0080, IntPtr.Zero, smallIcon);

            IntPtr fc = N.GetDlgItem(h, IDC_FONT);
            foreach (string f in GetFontNames()) N.SendMessage(fc, CB_ADDSTRING, IntPtr.Zero, f);
            Fill(h, IDC_LANG, new[] { Lang.T("자동", "Auto"), "한국어", "English" });   // 순서 = Lang.Auto, Korean, English
            Fill(h, IDC_POS, L(PosKo, PosEn));
            FillMonitors(h);
            Fill(h, IDC_LEVELS, L(LevelKo, LevelEn));
            Fill(h, IDC_BASEMODE, L(BaseKo, BaseEn));
            Fill(h, IDC_WARNAT, PctItems);
            Fill(h, IDC_DANGERAT, PctItems);
            N.SendDlgItemMessage(h, IDC_SPIN, UDM_SETRANGE32, (IntPtr)Settings.MinSize, (IntPtr)Settings.MaxSize);
            N.SendDlgItemMessage(h, IDC_OFFXSPIN, UDM_SETRANGE32, (IntPtr)(-Settings.MaxOffsetX), (IntPtr)Settings.MaxOffsetX);
            N.SendDlgItemMessage(h, IDC_OFFYSPIN, UDM_SETRANGE32, (IntPtr)(-Settings.MaxOffsetY), (IntPtr)Settings.MaxOffsetY);
            N.SendDlgItemMessage(h, IDC_LABEL, EM_LIMITTEXT, (IntPtr)Settings.MaxLabel, IntPtr.Zero);
            bool startup = pendingStartup >= 0 ? pendingStartup == 1 : Startup.IsEnabled();
            N.CheckDlgButton(h, IDC_STARTUP, startup ? 1u : 0u);
            CreateTips(h);
            LoadControls(h);
            loading = false;
        }

        // '모니터' 목록: 주 모니터 / 모든 모니터 / 연결된 모니터(왼쪽부터). 목록 위치 → 설정값은 monitorValues 로
        static readonly List<int> monitorValues = new List<int>();

        static void FillMonitors(IntPtr h)
        {
            IntPtr cb = N.GetDlgItem(h, IDC_MONITOR);
            N.SendMessage(cb, CB_RESETCONTENT, IntPtr.Zero, IntPtr.Zero);
            monitorValues.Clear();
            N.SendMessage(cb, CB_ADDSTRING, IntPtr.Zero, Lang.T("주 모니터", "Main monitor"));
            monitorValues.Add(Settings.MonMain);
            N.SendMessage(cb, CB_ADDSTRING, IntPtr.Zero, Lang.T("모든 모니터", "All monitors"));
            monitorValues.Add(Settings.MonAll);
            List<Displays.Info> mons = Displays.Refresh();
            for (int k = 0; k < mons.Count && k < Settings.MaxMonitors; k++)
            {
                N.SendMessage(cb, CB_ADDSTRING, IntPtr.Zero, Displays.Label(mons, k));
                monitorValues.Add(Settings.MonFirst + k);
            }
            // 골라 둔 모니터가 지금 연결돼 있지 않으면 설정은 그대로 두고(그동안은 주 모니터에 표시) 목록에만 따로 보여 준다
            int want = App.Cur.Monitor;
            if (want >= Settings.MonFirst && !monitorValues.Contains(want))
            {
                N.SendMessage(cb, CB_ADDSTRING, IntPtr.Zero, Lang.T("모니터 ", "Monitor ") + (want - Settings.MonFirst + 1)
                    + Lang.T(" (왼쪽부터) · 지금 연결 안 됨 → 주 모니터에 표시", " (from left) · not connected → shown on main"));
                monitorValues.Add(want);
            }
        }

        static void SelectMonitor(IntPtr h)
        {
            int i = monitorValues.IndexOf(App.Cur.Monitor);
            N.SendDlgItemMessage(h, IDC_MONITOR, CB_SETCURSEL, (IntPtr)(i < 0 ? 0 : i), IntPtr.Zero);
        }

        // 모니터를 연결/분리하면(WM_DISPLAYCHANGE) 목록을 다시 채운다
        public static void RefreshMonitors(IntPtr h)
        {
            bool was = loading;
            loading = true;
            FillMonitors(h);
            SelectMonitor(h);
            loading = was;
        }

        // App.Cur 의 값을 화면 컨트롤에 반영
        static void LoadControls(IntPtr h)
        {
            bool was = loading;
            loading = true;
            IntPtr fc = N.GetDlgItem(h, IDC_FONT);
            int idx = (int)(long)N.SendMessage(fc, CB_FINDSTRINGEXACT, (IntPtr)(-1), App.Cur.FontName);
            if (idx < 0) idx = (int)(long)N.SendMessage(fc, CB_ADDSTRING, IntPtr.Zero, App.Cur.FontName);
            N.SendMessage(fc, CB_SETCURSEL, (IntPtr)idx, IntPtr.Zero);
            N.SendDlgItemMessage(h, IDC_SPIN, UDM_SETPOS32, IntPtr.Zero, (IntPtr)App.Cur.FontSize);
            N.CheckDlgButton(h, IDC_BOLD, App.Cur.Bold ? 1u : 0u);
            N.SetWindowText(N.GetDlgItem(h, IDC_LABEL), App.Cur.Label);
            N.SendDlgItemMessage(h, IDC_POS, CB_SETCURSEL, (IntPtr)App.Cur.Position, IntPtr.Zero);
            SelectMonitor(h);
            N.SendDlgItemMessage(h, IDC_OFFXSPIN, UDM_SETPOS32, IntPtr.Zero, (IntPtr)App.Cur.OffsetX);
            N.SendDlgItemMessage(h, IDC_OFFYSPIN, UDM_SETPOS32, IntPtr.Zero, (IntPtr)App.Cur.OffsetY);
            N.SendDlgItemMessage(h, IDC_LEVELS, CB_SETCURSEL, (IntPtr)(App.Cur.Levels - 1), IntPtr.Zero);
            N.SendDlgItemMessage(h, IDC_BASEMODE, CB_SETCURSEL, (IntPtr)App.Cur.BaseMode, IntPtr.Zero);
            SetPct(h, IDC_WARNAT, App.Cur.WarnAt);
            SetPct(h, IDC_DANGERAT, App.Cur.DangerAt);
            N.CheckDlgButton(h, IDC_WARNAUTO, App.Cur.WarnAuto ? 1u : 0u);
            N.CheckDlgButton(h, IDC_DANGERAUTO, App.Cur.DangerAuto ? 1u : 0u);
            N.CheckDlgButton(h, IDC_ALERTONLY, App.Cur.AlertOnly ? 1u : 0u);
            N.CheckDlgButton(h, IDC_CLEANMENU, App.Cur.CleanMenu ? 1u : 0u);
            N.CheckDlgButton(h, IDC_AUTOCLEAN, App.Cur.AutoClean ? 1u : 0u);
            N.SendDlgItemMessage(h, IDC_LANG, CB_SETCURSEL, (IntPtr)App.Cur.Language, IntPtr.Zero);
            UpdateEnables(h);
            loading = was;
        }

        static void UpdateEnables(IntPtr h)
        {
            bool warn = App.Cur.Levels >= 3, danger = App.Cur.Levels >= 2;
            foreach (int id in new[] { IDC_WARNLBL, IDC_WARNAT, IDC_WARNUNIT, IDC_WARNCHIP, IDC_WARNAUTO })
                N.EnableWindow(N.GetDlgItem(h, id), warn);
            foreach (int id in new[] { IDC_DANGERLBL, IDC_DANGERAT, IDC_DANGERUNIT, IDC_DANGERCHIP, IDC_DANGERAUTO, IDC_ALERTONLY, IDC_AUTOCLEAN })
                N.EnableWindow(N.GetDlgItem(h, id), danger);
            RefreshChips(h);
        }

        public static void RefreshChips(IntPtr h)
        {
            SetChip(h, IDC_BASECHIP, App.BaseColor(), true);
            SetChip(h, IDC_WARNCHIP, App.WarnColor(), App.Cur.Levels >= 3);
            SetChip(h, IDC_DANGERCHIP, App.DangerColor(), App.Cur.Levels >= 2);
        }

        // 버튼 안에 색 견본(테두리 있는 사각형) 비트맵을 넣는다
        static unsafe void SetChip(IntPtr h, int id, int color, bool enabled)
        {
            IntPtr btn = N.GetDlgItem(h, id);
            N.RECT rc;
            N.GetClientRect(btn, out rc);
            int padY = Math.Max(3, rc.Bottom / 4), padX = Math.Max(4, rc.Bottom / 3);
            int w = Math.Max(4, rc.Right - padX * 2), ht = Math.Max(4, rc.Bottom - padY * 2);
            int r = color & 0xFF, g = (color >> 8) & 0xFF, b = (color >> 16) & 0xFF;
            if (!enabled) { r = (r + 3 * 200) / 4; g = (g + 3 * 200) / 4; b = (b + 3 * 200) / 4; }   // 사용 안 하는 단계는 흐리게
            int br = enabled ? 0x70 : 0xB0;
            var bi = new N.BITMAPINFOHEADER();
            bi.biSize = Marshal.SizeOf(typeof(N.BITMAPINFOHEADER));
            bi.biWidth = w; bi.biHeight = -ht; bi.biPlanes = 1; bi.biBitCount = 24;
            IntPtr bits;
            IntPtr bmp = N.CreateDIBSection(IntPtr.Zero, ref bi, 0, out bits, IntPtr.Zero, 0);
            if (bmp == IntPtr.Zero) return;
            int stride = (w * 3 + 3) & ~3;
            byte* p = (byte*)bits.ToPointer();
            for (int y = 0; y < ht; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    bool edge = x == 0 || y == 0 || x == w - 1 || y == ht - 1;
                    byte* q = p + y * stride + x * 3;
                    q[0] = (byte)(edge ? br : b); q[1] = (byte)(edge ? br : g); q[2] = (byte)(edge ? br : r);
                }
            }
            IntPtr old = N.SendMessage(btn, BM_SETIMAGE, IntPtr.Zero /*IMAGE_BITMAP*/, bmp);
            if (old != IntPtr.Zero && old != bmp) N.DeleteObject(old);
        }

        static void OnCommand(IntPtr h, int id, int code)
        {
            if (loading) return;
            if (id >= IDC_PRESET && id < IDC_PRESET + 3)
            {
                ApplyPreset(h, id - IDC_PRESET);
                return;
            }
            switch (id)
            {
                case IDC_FONT:
                    if (code == 1 /*CBN_SELCHANGE*/)
                    {
                        string f = ComboText(N.GetDlgItem(h, IDC_FONT));
                        if (f.Length > 0) { App.Cur.FontName = f; App.Preview(); }
                    }
                    break;
                case IDC_SIZE:
                    if (code == 0x0300 /*EN_CHANGE*/)
                    {
                        bool ok;
                        int v = (int)N.GetDlgItemInt(h, IDC_SIZE, out ok, false);
                        if (ok && v >= Settings.MinSize && v <= Settings.MaxSize && v != App.Cur.FontSize)
                        {
                            App.Cur.FontSize = v;
                            App.Preview();
                        }
                    }
                    break;
                case IDC_BOLD:
                    App.Cur.Bold = IsChecked(h, IDC_BOLD);
                    App.Preview();
                    break;
                case IDC_LABEL:
                    if (code == 0x0300)
                    {
                        App.Cur.Label = GetText(N.GetDlgItem(h, IDC_LABEL)).Trim();
                        App.Preview();
                    }
                    break;
                case IDC_POS:
                    if (code == 1)
                    {
                        int i = Sel(h, IDC_POS);
                        if (i >= 0) { App.Cur.Position = i; App.Preview(); }
                    }
                    break;
                case IDC_MONITOR:
                    if (code == 1)
                    {
                        int i = Sel(h, IDC_MONITOR);
                        if (i >= 0 && i < monitorValues.Count) { App.Cur.Monitor = monitorValues[i]; App.Preview(); }
                    }
                    break;
                case IDC_OFFX:
                case IDC_OFFY:
                    if (code == 0x0300)
                    {
                        bool ok;
                        int v = (int)N.GetDlgItemInt(h, id, out ok, true);
                        int max = id == IDC_OFFX ? Settings.MaxOffsetX : Settings.MaxOffsetY;
                        if (ok && v >= -max && v <= max)
                        {
                            if (id == IDC_OFFX) App.Cur.OffsetX = v; else App.Cur.OffsetY = v;
                            App.Preview();
                        }
                    }
                    break;
                case IDC_LEVELS:
                    if (code == 1)
                    {
                        int i = Sel(h, IDC_LEVELS);
                        if (i >= 0) { App.Cur.Levels = i + 1; UpdateEnables(h); App.Preview(); }
                    }
                    break;
                case IDC_BASEMODE:
                    if (code == 1)
                    {
                        int i = Sel(h, IDC_BASEMODE);
                        if (i >= 0) { App.Cur.BaseMode = i; RefreshChips(h); App.PreviewStage(0); }
                    }
                    break;
                case IDC_BASECHIP: PickColor(h, 0); break;
                case IDC_WARNCHIP: PickColor(h, 1); break;
                case IDC_DANGERCHIP: PickColor(h, 2); break;
                case IDC_WARNAUTO:
                    App.Cur.WarnAuto = IsChecked(h, IDC_WARNAUTO);
                    RefreshChips(h);
                    App.PreviewStage(1);
                    break;
                case IDC_DANGERAUTO:
                    App.Cur.DangerAuto = IsChecked(h, IDC_DANGERAUTO);
                    RefreshChips(h);
                    App.PreviewStage(2);
                    break;
                case IDC_WARNAT:
                case IDC_DANGERAT:
                    if (code == 1 /*CBN_SELCHANGE*/ || code == 5 /*CBN_EDITCHANGE*/)
                    {
                        int v = ReadPct(h, id, code);
                        if (v >= Settings.MinPct && v <= Settings.MaxPct)
                        {
                            if (id == IDC_WARNAT) App.Cur.WarnAt = v; else App.Cur.DangerAt = v;
                            App.Preview();   // 지금 사용량이 새 기준을 넘으면 바로 색이 바뀐다
                        }
                    }
                    break;
                case IDC_ALERTONLY:
                    App.Cur.AlertOnly = IsChecked(h, IDC_ALERTONLY);
                    App.Preview();   // 설정 창이 열려 있는 동안은 흐리게 보인다
                    break;
                case IDC_LANG:
                    if (code == 1)
                    {
                        int i = Sel(h, IDC_LANG);
                        if (i >= Lang.Auto && i <= Lang.English && i != App.Cur.Language)
                        {
                            bool wasKo = Lang.Ko;
                            App.Cur.Language = i;
                            Lang.Set(i);
                            App.OnLanguageChanged();
                            if (Lang.Ko != wasKo) App.RequestRelang();   // 보이는 언어가 바뀔 때만 창을 다시 만든다
                        }
                    }
                    break;
                case IDC_CLEANMENU: App.Cur.CleanMenu = IsChecked(h, IDC_CLEANMENU); break;
                case IDC_AUTOCLEAN: App.Cur.AutoClean = IsChecked(h, IDC_AUTOCLEAN); break;
                case IDOK: Close(h, true); break;
                case IDCANCEL: Close(h, false); break;
                case IDC_EXIT: App.RequestExit(); break;
            }
        }

        // 추천 스타일 3가지 (글꼴·크기·색만 바꾸고, 앞 글자·위치·표시 조건은 그대로 둔다)
        static void ApplyPreset(IntPtr h, int n)
        {
            Settings s = App.Cur;
            s.WarnAt = 80; s.DangerAt = 90;
            s.WarnAuto = true; s.DangerAuto = true;
            if (n == 0)        // 심플: 시계와 똑같은 모양, 90% 이상만 연한 빨강
            {
                s.FontName = Fonts.Clock; s.FontSize = 9; s.Bold = false;
                s.BaseMode = Settings.BaseAuto; s.Levels = 2;
            }
            else if (n == 1)   // 또렷하게: 조금 크고 굵게, 주의/위험 3단계
            {
                s.FontName = Fonts.Semibold; s.FontSize = 10; s.Bold = Fonts.SemiboldNeedsBold;
                s.BaseMode = Settings.BaseAuto; s.Levels = 3;
            }
            else               // 강조색: Windows 강조색 글씨, 주의/위험 3단계
            {
                s.FontName = Fonts.Semibold; s.FontSize = 9; s.Bold = Fonts.SemiboldNeedsBold;
                s.BaseMode = Settings.BaseAccent; s.Levels = 3;
            }
            LoadControls(h);
            App.EndPreview();
        }

        static void Close(IntPtr h, bool save)
        {
            if (save)
            {
                bool ok;
                int v = (int)N.GetDlgItemInt(h, IDC_SIZE, out ok, false);
                if (ok) App.Cur.FontSize = Settings.Clamp(v, Settings.MinSize, Settings.MaxSize);
                App.Cur.Label = GetText(N.GetDlgItem(h, IDC_LABEL)).Trim();
                App.Cur.OffsetX = Settings.Clamp(App.Cur.OffsetX, -Settings.MaxOffsetX, Settings.MaxOffsetX);
                App.Cur.OffsetY = Settings.Clamp(App.Cur.OffsetY, -Settings.MaxOffsetY, Settings.MaxOffsetY);
                if (App.Cur.Levels == 3 && App.Cur.WarnAt >= App.Cur.DangerAt)
                    App.Cur.WarnAt = Math.Max(Settings.MinPct, App.Cur.DangerAt - 5);   // 주의 기준은 위험보다 낮게
                App.Saved = App.Cur.Clone();
                App.Saved.Save();
                Startup.Set(IsChecked(h, IDC_STARTUP), App.ExePath);
            }
            else
            {
                App.Cur = App.Saved.Clone();   // 미리보기 되돌리기 (언어 포함)
                Lang.Set(App.Saved.Language);
                App.OnLanguageChanged();
            }
            App.EndPreview();
            N.DestroyWindow(h);
        }

        // which: 0 기본 색, 1 주의, 2 위험
        static void PickColor(IntPtr h, int which)
        {
            int current = which == 0 ? App.BaseColor() : which == 1 ? App.WarnColor() : App.DangerColor();
            var cc = new N.CHOOSECOLOR();
            cc.lStructSize = Marshal.SizeOf(typeof(N.CHOOSECOLOR));
            cc.hwndOwner = h;
            cc.rgbResult = current;
            cc.Flags = 0x1 | 0x2 | 0x100;   // CC_RGBINIT | CC_FULLOPEN | CC_ANYCOLOR
            IntPtr cust = Marshal.AllocHGlobal(16 * 4);
            try
            {
                Marshal.Copy(customColors, 0, cust, 16);
                cc.lpCustColors = cust;
                bool ok = N.ChooseColor(ref cc);
                Marshal.Copy(cust, customColors, 0, 16);
                if (!ok) return;
            }
            finally { Marshal.FreeHGlobal(cust); }

            int chosen = cc.rgbResult & 0xFFFFFF;
            if (which == 0) { App.Cur.Color = chosen; App.Cur.BaseMode = Settings.BaseCustom; }
            else if (which == 1) { App.Cur.WarnColor = chosen; App.Cur.WarnAuto = false; }
            else { App.Cur.DangerColor = chosen; App.Cur.DangerAuto = false; }
            LoadControls(h);
            App.PreviewStage(which);
        }

        static void SetPct(IntPtr h, int id, int v)
        {
            IntPtr cb = N.GetDlgItem(h, id);
            for (int i = 0; i < PctItems.Length; i++)
            {
                if (PctValue(PctItems[i]) == v) { N.SendMessage(cb, CB_SETCURSEL, (IntPtr)i, IntPtr.Zero); return; }
            }
            N.SendMessage(cb, CB_SETCURSEL, (IntPtr)(-1), IntPtr.Zero);
            N.SetWindowText(cb, v + "%");
        }

        static int ReadPct(IntPtr h, int id, int code)
        {
            IntPtr cb = N.GetDlgItem(h, id);
            if (code == 1)
            {
                int i = (int)(long)N.SendMessage(cb, CB_GETCURSEL, IntPtr.Zero, IntPtr.Zero);
                return i >= 0 && i < PctItems.Length ? PctValue(PctItems[i]) : -1;
            }
            return PctValue(GetText(cb));
        }

        // "85", "85%", "90% · 과다" → 숫자만
        static int PctValue(string s)
        {
            s = (s ?? "").Trim();
            int v = 0, n = 0;
            while (n < s.Length && n < 3 && s[n] >= '0' && s[n] <= '9') { v = v * 10 + (s[n] - '0'); n++; }
            return n == 0 ? -1 : v;
        }

        static string GetText(IntPtr hwnd)
        {
            var sb = new StringBuilder(64);
            N.GetWindowText(hwnd, sb, sb.Capacity);
            return sb.ToString();
        }

        static void Fill(IntPtr h, int id, string[] items)
        {
            IntPtr cb = N.GetDlgItem(h, id);
            foreach (string s in items) N.SendMessage(cb, CB_ADDSTRING, IntPtr.Zero, s);
        }

        static int Sel(IntPtr h, int id)
        {
            return (int)(long)N.SendDlgItemMessage(h, id, CB_GETCURSEL, IntPtr.Zero, IntPtr.Zero);
        }

        // 마우스를 올리면 나오는 설명
        static void CreateTips(IntPtr h)
        {
            const int CW = unchecked((int)0x80000000);
            IntPtr tip = N.CreateWindowEx(0x8 /*WS_EX_TOPMOST*/, "tooltips_class32", null,
                unchecked((int)0x80000003) /*WS_POPUP | TTS_ALWAYSTIP | TTS_NOPREFIX*/, CW, CW, CW, CW, h, IntPtr.Zero, App.Instance, IntPtr.Zero);
            if (tip == IntPtr.Zero) return;
            N.SendMessage(tip, 0x0418 /*TTM_SETMAXTIPWIDTH*/, IntPtr.Zero, (IntPtr)500);
            string[] presetTips = L(PresetTipKo, PresetTipEn);
            for (int i = 0; i < presetTips.Length; i++) AddTip(tip, h, IDC_PRESET + i, presetTips[i]);
            AddTip(tip, h, IDC_LANG, Lang.T("자동은 Windows 표시 언어를 따릅니다 (한국어가 아니면 English).",
                "Auto follows your Windows display language (English unless it's Korean)."));
            AddTip(tip, h, IDC_LABEL, Lang.T("작업 표시줄에서 숫자 앞에 붙는 글자입니다. 예: RAM, 메모리, MEM",
                "Text shown before the number on the taskbar, e.g. RAM, MEM, Memory"));
            AddTip(tip, h, IDC_POS, Lang.T("왼쪽 끝에 날씨(위젯)가 있으면 '가로' 값을 늘려 옆으로 옮기세요.",
                "If the weather widget is at the far left, increase X to move past it."));
            AddTip(tip, h, IDC_MONITOR, Lang.T("보조 모니터에 표시하려면 Windows 설정 > 개인 설정 > 작업 표시줄 > 작업 표시줄 동작에서 '모든 디스플레이에 작업 표시줄 표시'를 켜야 합니다. 고른 모니터가 연결돼 있지 않거나 작업 표시줄이 없으면 주 모니터에 표시합니다.",
                "To show it on other monitors, turn on 'Show my taskbar on all displays' in Windows Settings > Personalization > Taskbar > Taskbar behaviors. If the chosen monitor isn't connected or has no taskbar, it shows on the main monitor."));
            AddTip(tip, h, IDC_OFFX, Lang.T("+는 오른쪽, -는 왼쪽으로 옮깁니다 (픽셀)", "+ moves right, - moves left (pixels)"));
            AddTip(tip, h, IDC_OFFY, Lang.T("+는 아래, -는 위로 옮깁니다 (픽셀)", "+ moves down, - moves up (pixels)"));
            AddTip(tip, h, IDC_ALERTONLY, Lang.T("2단계는 위험 기준부터, 3단계는 주의 기준부터 나타납니다. 숨겨져 있을 때는 시작 메뉴에서 RAM Monitor를 실행하면 설정 창이 열립니다.",
                "With 2 levels it appears from the danger level, with 3 levels from the warning level. While it's hidden, run RAM Monitor from the Start menu to open Settings."));
            AddTip(tip, h, IDC_CLEANMENU, Lang.T("작업 표시줄 글자를 우클릭하면 '메모리 정리'가 나옵니다. 지금 쓰지 않는 프로그램의 메모리를 비워 사용률을 낮춥니다. 그 프로그램을 다시 쓰면 메모리도 다시 올라가므로 효과는 잠깐입니다.",
                "Right-click the taskbar text to find 'Free up memory'. It empties memory held by programs you aren't using to lower usage. The effect is temporary, since memory goes back up when those programs are used again."));
            AddTip(tip, h, IDC_AUTOCLEAN, Lang.T("사용량이 위험 기준을 10초 넘게 넘으면 자동으로 정리합니다. 지금 쓰고 있는 프로그램은 건드리지 않고, 한 번 정리하면 30분 동안은 다시 하지 않습니다.",
                "Frees up memory when usage stays above the danger level for more than 10 seconds. It leaves the program you're using alone and won't run again for 30 minutes."));
        }

        static void AddTip(IntPtr tip, IntPtr h, int id, string text)
        {
            var ti = new N.TOOLINFO();
            ti.cbSize = Marshal.SizeOf(typeof(N.TOOLINFO));
            ti.uFlags = 0x0001 /*TTF_IDISHWND*/ | 0x0010 /*TTF_SUBCLASS*/;
            ti.hwnd = h;
            ti.uId = N.GetDlgItem(h, id);
            ti.lpszText = text;
            N.SendMessage(tip, 0x0432 /*TTM_ADDTOOLW*/, IntPtr.Zero, ref ti);
        }

        static List<string> GetFontNames()
        {
            fontSet = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
            IntPtr dc = N.GetDC(IntPtr.Zero);
            var lf = new N.LOGFONT();
            lf.lfCharSet = 1;   // DEFAULT_CHARSET: 모든 글꼴
            lf.lfFaceName = "";
            N.EnumFontFamiliesEx(dc, ref lf, fontProc, IntPtr.Zero, 0);
            N.ReleaseDC(IntPtr.Zero, dc);
            var list = new List<string>(fontSet.Keys);
            fontSet = null;
            return list;
        }

        static int OnFont(IntPtr logFont, IntPtr textMetric, uint fontType, IntPtr lParam)
        {
            string name = Marshal.PtrToStringUni(new IntPtr(logFont.ToInt64() + 28));   // LOGFONTW.lfFaceName
            if (!string.IsNullOrEmpty(name) && name[0] != '@' && (fontType & 1 /*RASTER_FONTTYPE*/) == 0) fontSet[name] = true;
            return 1;
        }

        static string ComboText(IntPtr combo)
        {
            int i = (int)(long)N.SendMessage(combo, CB_GETCURSEL, IntPtr.Zero, IntPtr.Zero);
            if (i < 0) return "";
            int len = (int)(long)N.SendMessage(combo, CB_GETLBTEXTLEN, (IntPtr)i, IntPtr.Zero);
            var sb = new StringBuilder(len + 2);
            N.SendMessage(combo, CB_GETLBTEXT, (IntPtr)i, sb);
            return sb.ToString();
        }

        static bool IsChecked(IntPtr h, int id) { return N.IsDlgButtonChecked(h, id) == 1; }
    }
}
