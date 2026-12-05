// Common.cs — RamMonitor.exe 와 RamMonitor-Setup.exe 가 함께 쓰는 코드
//   - Win32 API 선언(N)
//   - 메모리 대화상자 템플릿(DlgTemplate): 리소스 컴파일러 없이 표준 Win32 대화상자를 만든다
//   - Windows 시작 시 자동 실행 등록(Startup)
using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

namespace RamMonitor
{
    static class Shared
    {
        public const string AppName = "RAM Monitor";
        public const string Version = "1.5.0";
        public const string ExeName = "RamMonitor.exe";
        public const string MainWindowClass = "RamMonitor_Main";
        public const string StartupArg = "/startup";   // 부팅 시 실행: 설정 창 없이 표시만
        public const uint WM_APP_SETTINGS = 0x8001;     // WM_APP+1: 설정 창 열기
        public const uint WM_APP_EXIT = 0x8002;         // WM_APP+2: 프로그램 종료
        public const uint WM_APP_CLEANED = 0x8003;      // WM_APP+3: 메모리 정리 끝 (wParam = 확보한 MB, lParam = 1이면 자동 정리)
        public const uint WM_APP_CLEAN = 0x8004;        // WM_APP+4: 메모리 정리 시작 (우클릭 메뉴와 같음)

        public static string InstallDir
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Programs\RamMonitor"); }
        }
    }

    // 화면 언어: 자동(Windows 표시 언어가 한국어면 한국어, 그 밖에는 영어) / 한국어 / English
    static class Lang
    {
        public const int Auto = 0, Korean = 1, English = 2;
        public static bool Ko = true;

        public static void Set(int mode) { Ko = mode == Korean ? true : mode == English ? false : SystemIsKorean(); }

        public static bool SystemIsKorean()
        {
            try { return (N.GetUserDefaultUILanguage() & 0x3FF) == 0x12; }   // LANG_KOREAN
            catch { return false; }
        }

        public static string T(string ko, string en) { return Ko ? ko : en; }

        // 앱에서 고른 언어 (설치·제거 프로그램도 같은 언어로 보이도록)
        public static int Saved()
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(@"Software\RamMonitor"))
                {
                    object v = k == null ? null : k.GetValue("Language");
                    if (v is int && (int)v >= Auto && (int)v <= English) return (int)v;
                }
            }
            catch { }
            return Auto;
        }
    }

    // Windows 시작 시 자동 실행: HKCU\...\Run 값 + 작업 관리자에서 '사용 안 함'으로 바꾼 상태(StartupApproved)까지 반영
    static class Startup
    {
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string ApprovedKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
        const string ValueName = "RamMonitor";

        public static bool IsEnabled()
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey))
                {
                    if (k == null || k.GetValue(ValueName) == null) return false;
                }
                using (RegistryKey a = Registry.CurrentUser.OpenSubKey(ApprovedKey))
                {
                    byte[] b = a == null ? null : a.GetValue(ValueName) as byte[];
                    if (b != null && b.Length > 0 && (b[0] & 1) != 0) return false;
                }
                return true;
            }
            catch { return false; }
        }

        public static void Set(bool enable, string exePath)
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.CreateSubKey(RunKey))
                {
                    if (enable) k.SetValue(ValueName, "\"" + exePath + "\" " + Shared.StartupArg);
                    else k.DeleteValue(ValueName, false);
                }
                using (RegistryKey a = Registry.CurrentUser.OpenSubKey(ApprovedKey, true))
                {
                    if (a != null) a.DeleteValue(ValueName, false);
                }
            }
            catch { }
        }
    }

    // DLGTEMPLATEEX 를 메모리에서 조립한다. 단위는 대화상자 단위(DLU)라서 DPI 가 바뀌어도 Windows 가 알아서 맞춰 준다.
    sealed class DlgTemplate
    {
        readonly MemoryStream ms = new MemoryStream();
        readonly BinaryWriter bw;
        readonly int countPos;
        int count;

        public DlgTemplate(string title, uint style, uint exStyle, short cx, short cy, string font, ushort pointSize)
        {
            bw = new BinaryWriter(ms);
            bw.Write((ushort)1); bw.Write((ushort)0xFFFF); bw.Write(0u); bw.Write(exStyle); bw.Write(style);
            countPos = (int)ms.Position; bw.Write((ushort)0);
            bw.Write((short)0); bw.Write((short)0); bw.Write(cx); bw.Write(cy);
            bw.Write((ushort)0); bw.Write((ushort)0);       // 메뉴 없음, 기본 클래스
            Str(title);
            bw.Write(pointSize); bw.Write((ushort)400); bw.Write((byte)0); bw.Write((byte)1);
            Str(font);
        }

        void Str(string s)
        {
            foreach (char c in s ?? "") bw.Write((ushort)c);
            bw.Write((ushort)0);
        }

        void Item(uint style, uint exStyle, short x, short y, short cx, short cy, int id)
        {
            while ((ms.Position & 3) != 0) bw.Write((byte)0);
            bw.Write(0u); bw.Write(exStyle); bw.Write(style | 0x50000000u);   // WS_CHILD | WS_VISIBLE
            bw.Write(x); bw.Write(y); bw.Write(cx); bw.Write(cy);
            bw.Write((uint)id);
            count++;
        }

        // 표준 컨트롤 atom: 0x80 Button, 0x81 Edit, 0x82 Static, 0x85 ComboBox
        public void Add(ushort atom, string text, int id, uint style, uint exStyle, short x, short y, short cx, short cy)
        {
            Item(style, exStyle, x, y, cx, cy, id);
            bw.Write((ushort)0xFFFF); bw.Write(atom);
            Str(text);
            bw.Write((ushort)0);
        }

        public void Add(string cls, string text, int id, uint style, uint exStyle, short x, short y, short cx, short cy)
        {
            Item(style, exStyle, x, y, cx, cy, id);
            Str(cls);
            Str(text);
            bw.Write((ushort)0);
        }

        IntPtr Alloc()
        {
            bw.Flush();
            byte[] b = ms.ToArray();
            b[countPos] = (byte)count; b[countPos + 1] = (byte)(count >> 8);
            IntPtr p = Marshal.AllocHGlobal(b.Length);
            Marshal.Copy(b, 0, p, b.Length);
            return p;
        }

        public IntPtr CreateModeless(IntPtr inst, N.WndProc proc)
        {
            IntPtr p = Alloc();
            try { return N.CreateDialogIndirectParam(inst, p, IntPtr.Zero, proc, IntPtr.Zero); }
            finally { Marshal.FreeHGlobal(p); }
        }

        public long ShowModal(IntPtr inst, N.WndProc proc)
        {
            IntPtr p = Alloc();
            try { return (long)N.DialogBoxIndirectParam(inst, p, IntPtr.Zero, proc, IntPtr.Zero); }
            finally { Marshal.FreeHGlobal(p); }
        }
    }

    static class N
    {
        public delegate IntPtr WndProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
        public delegate int EnumFontProc(IntPtr logFont, IntPtr textMetric, uint fontType, IntPtr lParam);
        public delegate bool MonitorEnumProc(IntPtr monitor, IntPtr dc, ref RECT rect, IntPtr data);

        [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
        [StructLayout(LayoutKind.Sequential)] public struct SIZE { public int cx, cy; }
        [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }

        [StructLayout(LayoutKind.Sequential)]
        public struct MSG { public IntPtr hwnd; public uint message; public IntPtr wParam, lParam; public uint time; public POINT pt; public uint lPrivate; }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct WNDCLASSEX
        {
            public int cbSize; public uint style; public IntPtr lpfnWndProc; public int cbClsExtra, cbWndExtra;
            public IntPtr hInstance, hIcon, hCursor, hbrBackground; public string lpszMenuName, lpszClassName; public IntPtr hIconSm;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct BLENDFUNCTION { public byte BlendOp, BlendFlags, SourceConstantAlpha, AlphaFormat; }

        [StructLayout(LayoutKind.Sequential)]
        public struct BITMAPINFOHEADER
        {
            public int biSize, biWidth, biHeight; public short biPlanes, biBitCount;
            public int biCompression, biSizeImage, biXPelsPerMeter, biYPelsPerMeter, biClrUsed, biClrImportant;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct MEMORYSTATUSEX
        {
            public uint dwLength, dwMemoryLoad;
            public ulong ullTotalPhys, ullAvailPhys, ullTotalPageFile, ullAvailPageFile, ullTotalVirtual, ullAvailVirtual, ullAvailExtendedVirtual;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct TEXTMETRIC
        {
            public int tmHeight, tmAscent, tmDescent, tmInternalLeading, tmExternalLeading, tmAveCharWidth, tmMaxCharWidth,
                       tmWeight, tmOverhang, tmDigitizedAspectX, tmDigitizedAspectY;
            public char tmFirstChar, tmLastChar, tmDefaultChar, tmBreakChar;
            public byte tmItalic, tmUnderlined, tmStruckOut, tmPitchAndFamily, tmCharSet;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct LOGFONT
        {
            public int lfHeight, lfWidth, lfEscapement, lfOrientation, lfWeight;
            public byte lfItalic, lfUnderline, lfStrikeOut, lfCharSet, lfOutPrecision, lfClipPrecision, lfQuality, lfPitchAndFamily;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string lfFaceName;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct CHOOSECOLOR
        {
            public int lStructSize; public IntPtr hwndOwner, hInstance; public int rgbResult; public IntPtr lpCustColors;
            public int Flags; public IntPtr lCustData, lpfnHook, lpTemplateName;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct INITCOMMONCONTROLSEX { public int dwSize, dwICC; }

        [StructLayout(LayoutKind.Sequential)]
        public struct MONITORINFO { public int cbSize; public RECT rcMonitor, rcWork; public uint dwFlags; }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct TOOLINFO
        {
            public int cbSize; public uint uFlags; public IntPtr hwnd, uId; public RECT rect; public IntPtr hinst;
            public string lpszText; public IntPtr lParam, lpReserved;
        }

        const string U = "user32.dll", G = "gdi32.dll", K = "kernel32.dll";
        const CharSet W = CharSet.Unicode;

        // user32
        [DllImport(U, CharSet = W)] public static extern ushort RegisterClassEx(ref WNDCLASSEX wc);
        [DllImport(U, CharSet = W)] public static extern IntPtr CreateWindowEx(int exStyle, string cls, string name, int style, int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr inst, IntPtr param);
        [DllImport(U, CharSet = W)] public static extern IntPtr DefWindowProc(IntPtr h, uint m, IntPtr w, IntPtr l);
        [DllImport(U, CharSet = W)] public static extern bool DestroyWindow(IntPtr h);
        [DllImport(U, CharSet = W)] public static extern int GetMessage(out MSG msg, IntPtr h, uint min, uint max);
        [DllImport(U, CharSet = W)] public static extern bool TranslateMessage(ref MSG msg);
        [DllImport(U, CharSet = W)] public static extern IntPtr DispatchMessage(ref MSG msg);
        [DllImport(U, CharSet = W)] public static extern bool IsDialogMessage(IntPtr dlg, ref MSG msg);
        [DllImport(U, CharSet = W)] public static extern void PostQuitMessage(int code);
        [DllImport(U, CharSet = W)] public static extern bool PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
        [DllImport(U, CharSet = W)] public static extern IntPtr SendMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
        [DllImport(U, CharSet = W)] public static extern IntPtr SendMessage(IntPtr h, uint m, IntPtr w, string l);
        [DllImport(U, CharSet = W)] public static extern IntPtr SendMessage(IntPtr h, uint m, IntPtr w, StringBuilder l);
        [DllImport(U, CharSet = W)] public static extern IntPtr SendMessage(IntPtr h, uint m, IntPtr w, ref TOOLINFO l);
        [DllImport(U, CharSet = W)] public static extern IntPtr FindWindow(string cls, string name);
        [DllImport(U, CharSet = W)] public static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string name);
        [DllImport(U, CharSet = W)] public static extern bool GetWindowRect(IntPtr h, out RECT r);
        [DllImport(U, CharSet = W)] public static extern bool GetClientRect(IntPtr h, out RECT r);
        [DllImport(U, CharSet = W)] public static extern int MapWindowPoints(IntPtr from, IntPtr to, ref RECT r, int n);
        [DllImport(U, CharSet = W)] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
        [DllImport(U, CharSet = W)] public static extern bool ShowWindow(IntPtr h, int cmd);
        [DllImport(U, CharSet = W)] public static extern bool IsWindow(IntPtr h);
        [DllImport(U, CharSet = W)] public static extern bool IsWindowVisible(IntPtr h);
        [DllImport(U, CharSet = W)] public static extern IntPtr GetParent(IntPtr h);
        [DllImport(U, CharSet = W)] public static extern IntPtr GetWindow(IntPtr h, uint cmd);
        [DllImport(U, CharSet = W)] public static extern IntPtr SetFocus(IntPtr h);
        [DllImport(U, CharSet = W)] public static extern IntPtr SetTimer(IntPtr h, IntPtr id, uint ms, IntPtr proc);
        [DllImport(U, CharSet = W)] public static extern bool KillTimer(IntPtr h, IntPtr id);
        [DllImport(U, CharSet = W)] public static extern uint GetDpiForWindow(IntPtr h);
        [DllImport(U, CharSet = W)] public static extern bool UpdateLayeredWindow(IntPtr h, IntPtr hdcDst, IntPtr pptDst, ref SIZE size, IntPtr hdcSrc, ref POINT pptSrc, int key, ref BLENDFUNCTION blend, int flags);
        [DllImport(U, CharSet = W)] public static extern bool GetCursorPos(out POINT p);
        [DllImport(U, CharSet = W)] public static extern bool SetForegroundWindow(IntPtr h);
        [DllImport(U, CharSet = W)] public static extern IntPtr GetForegroundWindow();
        [DllImport(U, CharSet = W)] public static extern bool AllowSetForegroundWindow(uint pid);
        [DllImport(U, CharSet = W)] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport(U, CharSet = W)] public static extern IntPtr CreatePopupMenu();
        [DllImport(U, CharSet = W)] public static extern bool AppendMenu(IntPtr menu, uint flags, IntPtr id, string text);
        [DllImport(U, CharSet = W)] public static extern bool DestroyMenu(IntPtr menu);
        [DllImport(U, CharSet = W)] public static extern int TrackPopupMenuEx(IntPtr menu, uint flags, int x, int y, IntPtr h, IntPtr tpm);
        [DllImport(U, CharSet = W)] public static extern uint RegisterWindowMessage(string s);
        [DllImport(U, CharSet = W)] public static extern IntPtr CreateDialogIndirectParam(IntPtr inst, IntPtr tmpl, IntPtr parent, WndProc proc, IntPtr param);
        [DllImport(U, CharSet = W)] public static extern IntPtr DialogBoxIndirectParam(IntPtr inst, IntPtr tmpl, IntPtr parent, WndProc proc, IntPtr param);
        [DllImport(U, CharSet = W)] public static extern bool EndDialog(IntPtr h, IntPtr result);
        [DllImport(U, CharSet = W)] public static extern IntPtr GetDlgItem(IntPtr h, int id);
        [DllImport(U, CharSet = W)] public static extern IntPtr SendDlgItemMessage(IntPtr h, int id, uint m, IntPtr w, IntPtr l);
        [DllImport(U, CharSet = W)] public static extern bool CheckDlgButton(IntPtr h, int id, uint check);
        [DllImport(U, CharSet = W)] public static extern uint IsDlgButtonChecked(IntPtr h, int id);
        [DllImport(U, CharSet = W)] public static extern uint GetDlgItemInt(IntPtr h, int id, out bool ok, bool signed);
        [DllImport(U, CharSet = W)] public static extern bool InvalidateRect(IntPtr h, IntPtr rect, bool erase);
        [DllImport(U, CharSet = W)] public static extern bool EnableWindow(IntPtr h, bool enable);
        [DllImport(U, CharSet = W)] public static extern int GetDlgCtrlID(IntPtr h);
        [DllImport(U, CharSet = W)] public static extern IntPtr GetSysColorBrush(int index);
        [DllImport(U, CharSet = W)] public static extern int GetWindowText(IntPtr h, StringBuilder sb, int n);
        [DllImport(U, CharSet = W)] public static extern bool SetWindowText(IntPtr h, string s);
        [DllImport(U, CharSet = W)] public static extern IntPtr LoadCursor(IntPtr inst, IntPtr id);
        [DllImport(U, CharSet = W)] public static extern IntPtr GetDC(IntPtr h);
        [DllImport(U, CharSet = W)] public static extern int ReleaseDC(IntPtr h, IntPtr dc);
        [DllImport(U, CharSet = W)] public static extern int GetSystemMetrics(int index);
        [DllImport(U, CharSet = W)] public static extern int MessageBox(IntPtr h, string text, string caption, uint type);
        [DllImport(U, CharSet = W)] public static extern bool EnumDisplayMonitors(IntPtr dc, IntPtr clip, MonitorEnumProc proc, IntPtr data);
        [DllImport(U, CharSet = W)] public static extern bool GetMonitorInfo(IntPtr monitor, ref MONITORINFO mi);
        [DllImport(U, CharSet = W)] public static extern IntPtr MonitorFromWindow(IntPtr h, uint flags);

        // gdi32
        [DllImport(G, CharSet = W)] public static extern IntPtr CreateCompatibleDC(IntPtr dc);
        [DllImport(G, CharSet = W)] public static extern bool DeleteDC(IntPtr dc);
        [DllImport(G, CharSet = W)] public static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
        [DllImport(G, CharSet = W)] public static extern bool DeleteObject(IntPtr obj);
        [DllImport(G, CharSet = W)] public static extern IntPtr CreateDIBSection(IntPtr dc, ref BITMAPINFOHEADER bi, uint usage, out IntPtr bits, IntPtr section, uint offset);
        [DllImport(G, CharSet = W)] public static extern IntPtr CreateFont(int h, int w, int esc, int orient, int weight, uint italic, uint underline, uint strike, uint charset, uint outPrec, uint clipPrec, uint quality, uint pitch, string face);
        [DllImport(G, CharSet = W)] public static extern int SetTextColor(IntPtr dc, int color);
        [DllImport(G, CharSet = W)] public static extern int SetBkMode(IntPtr dc, int mode);
        [DllImport(G, CharSet = W)] public static extern bool TextOut(IntPtr dc, int x, int y, string s, int n);
        [DllImport(G, CharSet = W)] public static extern bool GetTextExtentPoint32(IntPtr dc, string s, int n, out SIZE size);
        [DllImport(G, CharSet = W)] public static extern bool GetTextMetrics(IntPtr dc, out TEXTMETRIC tm);
        [DllImport(G, CharSet = W)] public static extern bool GdiFlush();
        [DllImport(G, CharSet = W)] public static extern IntPtr CreateSolidBrush(int color);
        [DllImport(G, CharSet = W)] public static extern int EnumFontFamiliesEx(IntPtr dc, ref LOGFONT lf, EnumFontProc proc, IntPtr lParam, uint flags);

        // kernel32
        [DllImport(K, CharSet = W)] public static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX m);
        [DllImport(K, CharSet = W)] public static extern IntPtr GetModuleHandle(string name);
        [DllImport(K, CharSet = W)] public static extern uint GetModuleFileName(IntPtr mod, StringBuilder sb, int n);
        [DllImport(K, CharSet = W)] public static extern IntPtr GetCurrentProcess();
        [DllImport(K, CharSet = W)] public static extern bool SetProcessWorkingSetSize(IntPtr p, IntPtr min, IntPtr max);
        [DllImport(K)] public static extern uint GetCurrentProcessId();
        [DllImport(K)] public static extern ushort GetUserDefaultUILanguage();
        [DllImport(K)] public static extern bool K32EnumProcesses([Out] uint[] pids, uint cb, out uint needed);
        [DllImport(K)] public static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
        [DllImport(K)] public static extern bool CloseHandle(IntPtr h);
        [DllImport(K)] public static extern bool K32EmptyWorkingSet(IntPtr process);
        [DllImport(K, CharSet = W)] public static extern bool QueryFullProcessImageName(IntPtr process, uint flags, StringBuilder name, ref int size);

        // 기타
        [DllImport("comdlg32.dll", CharSet = W)] public static extern bool ChooseColor(ref CHOOSECOLOR cc);
        [DllImport("comctl32.dll", CharSet = W)] public static extern bool InitCommonControlsEx(ref INITCOMMONCONTROLSEX icc);
        [DllImport("shell32.dll", CharSet = W)] public static extern uint ExtractIconEx(string file, int index, out IntPtr large, out IntPtr small, uint n);

        public static void InitCommonControls()
        {
            var icc = new INITCOMMONCONTROLSEX();
            icc.dwSize = 8; icc.dwICC = 0x40FF;   // ICC_WIN95_CLASSES | ICC_STANDARD_CLASSES
            InitCommonControlsEx(ref icc);
        }

        public static int LoWord(IntPtr p) { return (int)((long)p & 0xFFFF); }
        public static int HiWord(IntPtr p) { return (int)(((long)p >> 16) & 0xFFFF); }
    }
}
