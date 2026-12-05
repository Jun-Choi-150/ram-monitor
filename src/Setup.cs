// Setup.cs — RAM Monitor 설치/제거 프로그램 (관리자 권한 없이 현재 사용자에게 설치)
//   RamMonitor-Setup.exe                                  설치 창
//   RamMonitor-Setup.exe /silent [/nostartup] [/norun]    조용히 설치
//   uninstall.exe /uninstall [/silent]                    제거 ('설정 > 앱 > 설치된 앱'의 제거 버튼이 이것을 실행)
using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using Microsoft.Win32;

[assembly: AssemblyTitle("RAM Monitor Setup")]
[assembly: AssemblyDescription("RAM Monitor Setup")]
[assembly: AssemblyProduct("RAM Monitor")]
[assembly: AssemblyVersion("1.5.0.0")]
[assembly: AssemblyFileVersion("1.5.0.0")]

namespace RamMonitor
{
    static class Setup
    {
        const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\RamMonitor";
        const string SettingsKey = @"Software\RamMonitor";
        const int IDOK = 1, IDCANCEL = 2, IDC_STARTUP = 201, IDC_RUN = 202;

        static readonly N.WndProc dlgProc = DlgProc;
        static bool optStartup = true, optRun = true;
        static IntPtr bigIcon, smallIcon;

        static string SetupTitle { get { return Shared.AppName + Lang.T(" 설치", " Setup"); } }
        static string AppExe { get { return Path.Combine(Shared.InstallDir, Shared.ExeName); } }
        static string Uninstaller { get { return Path.Combine(Shared.InstallDir, "uninstall.exe"); } }
        static string ShortcutPath { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), Shared.AppName + ".lnk"); } }
        static string SelfPath { get { return Path.GetFullPath(Assembly.GetExecutingAssembly().Location); } }

        [STAThread]
        static int Main(string[] args)
        {
            bool silent = false, uninstall = false;
            Lang.Set(Lang.Saved());   // 앱에서 고른 언어, 없으면 Windows 표시 언어
            // 업데이트 설치라면 지금의 '시작 시 자동 실행' 상태를 그대로 유지
            using (RegistryKey k = Registry.CurrentUser.OpenSubKey(UninstallKey))
            {
                if (k != null) optStartup = Startup.IsEnabled();
            }
            foreach (string a in args)
            {
                string s = a.Trim().ToLowerInvariant();
                if (s == "/silent" || s == "/s") silent = true;
                else if (s == "/uninstall") uninstall = true;
                else if (s == "/nostartup") optStartup = false;
                else if (s == "/norun") optRun = false;
            }
            N.InitCommonControls();
            try
            {
                return uninstall ? Uninstall(silent) : Install(silent);
            }
            catch (Exception ex)
            {
                if (!silent) N.MessageBox(IntPtr.Zero, Lang.T("오류가 발생했습니다.\n\n", "An error occurred.\n\n") + ex.Message, Shared.AppName, 0x10 /*MB_ICONERROR*/);
                return 2;
            }
        }

        // ---------- 설치 ----------
        static int Install(bool silent)
        {
            if (!silent)
            {
                var t = new DlgTemplate(SetupTitle,
                    0x80C808C0 /*WS_POPUP|WS_CAPTION|WS_SYSMENU|DS_MODALFRAME|DS_SETFONT|DS_CENTER*/, 0x00040000 /*WS_EX_APPWINDOW*/,
                    250, 132, "Segoe UI", 9);
                t.Add(0x82, Lang.T("작업 표시줄 알림 영역 왼쪽에 현재 RAM 사용량을 표시하는 초경량 프로그램입니다. 관리자 권한 없이 현재 사용자 계정에 설치됩니다.",
                                   "A lightweight app that shows your current RAM usage on the taskbar, just left of the system tray. It installs for the current user only, without admin rights."),
                      -1, 0, 0, 10, 10, 230, 26);
                t.Add(0x82, Lang.T("설치 위치", "Install location"), -1, 0, 0, 10, 42, 230, 9);
                t.Add(0x81, Shared.InstallDir, -1, 0x0880 /*ES_READONLY|ES_AUTOHSCROLL*/, 0x200 /*WS_EX_CLIENTEDGE*/, 10, 53, 230, 13);
                t.Add(0x80, Lang.T("Windows 시작 시 자동 실행", "Start with Windows"), IDC_STARTUP, 0x00010003, 0, 10, 74, 230, 11);
                t.Add(0x80, Lang.T("설치 후 바로 실행", "Run after installing"), IDC_RUN, 0x00010003, 0, 10, 88, 230, 11);
                t.Add(0x82, "", -1, 0x10 /*SS_ETCHEDHORZ*/, 0, 10, 104, 230, 1);
                t.Add(0x80, Lang.T("설치", "Install"), IDOK, 0x00010001 /*BS_DEFPUSHBUTTON|WS_TABSTOP*/, 0, 136, 111, 50, 15);
                t.Add(0x80, Lang.T("취소", "Cancel"), IDCANCEL, 0x00010000, 0, 190, 111, 50, 15);
                if (t.ShowModal(N.GetModuleHandle(null), dlgProc) != IDOK) return 1;
            }

            CloseRunningApp();
            Directory.CreateDirectory(Shared.InstallDir);
            using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream(Shared.ExeName))
            using (FileStream f = File.Create(AppExe))
                s.CopyTo(f);
            if (!string.Equals(SelfPath, Path.GetFullPath(Uninstaller), StringComparison.OrdinalIgnoreCase))
                File.Copy(SelfPath, Uninstaller, true);

            CreateShortcut(ShortcutPath, AppExe, Lang.T("작업 표시줄에 RAM 사용량 표시", "Shows RAM usage on the taskbar"));
            RegisterUninstall();
            Startup.Set(optStartup, AppExe);

            if (!silent)
            {
                string msg = optRun
                    ? Lang.T("설치가 완료되었습니다.\n\n확인을 누르면 실행되고 작업 표시줄 오른쪽(알림 영역 왼쪽)에 RAM 사용량이 표시됩니다.\n표시된 글자를 마우스 오른쪽 버튼으로 클릭하면 설정/종료 메뉴가 나옵니다.",
                             "Setup is complete.\n\nClick OK to start it. Your RAM usage will appear on the right side of the taskbar, just left of the system tray.\nRight-click the text for Settings and Exit.")
                    : Lang.T("설치가 완료되었습니다.\n\n시작 메뉴의 'RAM Monitor'로 실행할 수 있습니다.",
                             "Setup is complete.\n\nYou can start it from 'RAM Monitor' in the Start menu.");
                N.MessageBox(IntPtr.Zero, msg, SetupTitle, 0x40 /*MB_ICONINFORMATION*/);
            }
            if (optRun)
            {
                var psi = new ProcessStartInfo(AppExe, silent ? Shared.StartupArg : "");
                psi.UseShellExecute = false;
                psi.WorkingDirectory = Shared.InstallDir;
                Process.Start(psi);
            }
            return 0;
        }

        static IntPtr DlgProc(IntPtr h, uint m, IntPtr w, IntPtr l)
        {
            switch (m)
            {
                case 0x0110: // WM_INITDIALOG
                    if (bigIcon == IntPtr.Zero) N.ExtractIconEx(SelfPath, 0, out bigIcon, out smallIcon, 1);
                    N.SendMessage(h, 0x0080 /*WM_SETICON*/, (IntPtr)1, bigIcon);
                    N.SendMessage(h, 0x0080, IntPtr.Zero, smallIcon);
                    N.CheckDlgButton(h, IDC_STARTUP, optStartup ? 1u : 0u);
                    N.CheckDlgButton(h, IDC_RUN, optRun ? 1u : 0u);
                    N.SetFocus(N.GetDlgItem(h, IDOK));
                    return IntPtr.Zero;   // 포커스를 직접 지정했으므로 FALSE
                case 0x0111: // WM_COMMAND
                    {
                        int id = N.LoWord(w);
                        if (id == IDOK)
                        {
                            optStartup = N.IsDlgButtonChecked(h, IDC_STARTUP) == 1;
                            optRun = N.IsDlgButtonChecked(h, IDC_RUN) == 1;
                            N.EndDialog(h, (IntPtr)IDOK);
                        }
                        else if (id == IDCANCEL) N.EndDialog(h, (IntPtr)IDCANCEL);
                        return (IntPtr)1;
                    }
                case 0x0010: // WM_CLOSE
                    N.EndDialog(h, (IntPtr)IDCANCEL);
                    return (IntPtr)1;
            }
            return IntPtr.Zero;
        }

        static void RegisterUninstall()
        {
            long size = 0;
            foreach (string f in Directory.GetFiles(Shared.InstallDir)) size += new FileInfo(f).Length;
            using (RegistryKey k = Registry.CurrentUser.CreateSubKey(UninstallKey))
            {
                k.SetValue("DisplayName", Shared.AppName);
                k.SetValue("DisplayVersion", Shared.Version);
                k.SetValue("Publisher", Shared.AppName);
                k.SetValue("DisplayIcon", AppExe + ",0");
                k.SetValue("InstallLocation", Shared.InstallDir);
                k.SetValue("UninstallString", "\"" + Uninstaller + "\" /uninstall");
                k.SetValue("QuietUninstallString", "\"" + Uninstaller + "\" /uninstall /silent");
                k.SetValue("InstallDate", DateTime.Now.ToString("yyyyMMdd"));
                k.SetValue("NoModify", 1, RegistryValueKind.DWord);
                k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
                k.SetValue("EstimatedSize", (int)Math.Max(1, size / 1024), RegistryValueKind.DWord);
            }
        }

        static void CreateShortcut(string lnk, string target, string description)
        {
            var link = (IShellLinkW)new CShellLink();
            try
            {
                link.SetPath(target);
                link.SetWorkingDirectory(Path.GetDirectoryName(target));
                link.SetDescription(description);
                link.SetIconLocation(target, 0);
                Directory.CreateDirectory(Path.GetDirectoryName(lnk));
                ((IPersistFile)link).Save(lnk, true);
            }
            finally { Marshal.ReleaseComObject(link); }
        }

        // 실행 중인 RAM Monitor 를 정상 종료시키고(작업 표시줄에서 깨끗이 사라지도록), 안 되면 강제 종료
        static void CloseRunningApp()
        {
            IntPtr w = N.FindWindow(Shared.MainWindowClass, null);
            if (w != IntPtr.Zero)
            {
                uint pid;
                N.GetWindowThreadProcessId(w, out pid);
                N.PostMessage(w, Shared.WM_APP_EXIT, IntPtr.Zero, IntPtr.Zero);
                try
                {
                    using (Process p = Process.GetProcessById((int)pid))
                    {
                        if (!p.WaitForExit(5000)) { p.Kill(); p.WaitForExit(3000); }
                    }
                }
                catch { }
            }
            foreach (Process p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(Shared.ExeName)))
            {
                try
                {
                    if (string.Equals(p.MainModule.FileName, AppExe, StringComparison.OrdinalIgnoreCase)) { p.Kill(); p.WaitForExit(3000); }
                }
                catch { }
                finally { p.Dispose(); }
            }
        }

        // ---------- 제거 ----------
        static int Uninstall(bool silent)
        {
            string title = Shared.AppName + Lang.T(" 제거", " Uninstall");
            if (!silent && N.MessageBox(IntPtr.Zero, Lang.T("RAM Monitor를 제거할까요?\n저장된 설정과 시작 프로그램 등록도 함께 삭제됩니다.",
                    "Uninstall RAM Monitor?\nYour saved settings and the startup entry will also be removed."),
                    title, 0x4 | 0x20 /*MB_YESNO | MB_ICONQUESTION*/) != 6 /*IDYES*/)
                return 1;

            CloseRunningApp();
            Startup.Set(false, null);
            TryDeleteFile(ShortcutPath);
            try { Registry.CurrentUser.DeleteSubKeyTree(SettingsKey, false); } catch { }
            try { Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, false); } catch { }
            TryDeleteFile(AppExe);
            RemoveInstallDir();

            if (!silent) N.MessageBox(IntPtr.Zero, Lang.T("RAM Monitor가 제거되었습니다.", "RAM Monitor has been uninstalled."), title, 0x40);
            return 0;
        }

        static void TryDeleteFile(string path)
        {
            try { if (File.Exists(path)) File.Delete(path); } catch { }
        }

        static void RemoveInstallDir()
        {
            string dir = Shared.InstallDir;
            // 안전장치: ...\Programs\RamMonitor 폴더 외에는 절대 지우지 않는다
            if (!dir.EndsWith(@"\Programs\RamMonitor", StringComparison.OrdinalIgnoreCase) || !Directory.Exists(dir)) return;
            if (!SelfPath.StartsWith(dir + "\\", StringComparison.OrdinalIgnoreCase))
            {
                try { Directory.Delete(dir, true); } catch { }
                return;
            }
            // 실행 중인 uninstall.exe 는 자기 자신을 지울 수 없으므로, 종료 2초 뒤 cmd 가 폴더를 지운다
            var psi = new ProcessStartInfo("cmd.exe", "/c ping 127.0.0.1 -n 3 >nul & rd /s /q \"" + dir + "\"");
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.WorkingDirectory = Path.GetTempPath();
            Process.Start(psi);
        }
    }

    [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
    class CShellLink { }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("000214F9-0000-0000-C000-000000000046")]
    interface IShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszFile, int cch, IntPtr pfd, uint fFlags);
        void GetIDList(out IntPtr ppidl);
        void SetIDList(IntPtr pidl);
        void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszName, int cch);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string pszName);
        void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszDir, int cch);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string pszDir);
        void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszArgs, int cch);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string pszArgs);
        void GetHotkey(out short pwHotkey);
        void SetHotkey(short wHotkey);
        void GetShowCmd(out int piShowCmd);
        void SetShowCmd(int iShowCmd);
        void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszIconPath, int cch, out int piIcon);
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string pszIconPath, int iIcon);
        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string pszPathRel, uint dwReserved);
        void Resolve(IntPtr hwnd, uint fFlags);
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string pszFile);
    }
}
