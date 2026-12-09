using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;

namespace PaviseApp
{
    internal static class UserLaunch
    {
        private const int SwcDesktop = 8;
        private const int SwfoNeedDispatch = 1;
        private const uint SvgioBackground = 0u;
        private const int SwShowNormal = 1;

        private static readonly Guid ClsidShellWindows = new Guid("9BA05972-F6A8-11CF-A442-00A0C90A8F39");
        private static readonly Guid SidTopLevelBrowser = new Guid("4C96BE40-915C-11CF-99D3-00AA004AE837");
        private static readonly Guid IidShellBrowser = new Guid("000214E2-0000-0000-C000-000000000046");
        private static readonly Guid IidDispatch = new Guid("00020400-0000-0000-C000-000000000046");

        [ComImport, Guid("6D5140C1-7436-11CE-8034-00AA006009FA"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IServiceProvider
        {
            [PreserveSig]
            int QueryService(ref Guid guidService, ref Guid riid, [MarshalAs(UnmanagedType.IUnknown)] out object ppvObject);
        }

        [ComImport, Guid("000214E2-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IShellBrowser
        {
            void _VtblGap1_12();
            [PreserveSig]
            int QueryActiveShellView([MarshalAs(UnmanagedType.Interface)] out IShellView ppshv);
        }

        [ComImport, Guid("000214E3-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IShellView
        {
            void _VtblGap1_12();
            [PreserveSig]
            int GetItemObject(uint uItem, ref Guid riid, [MarshalAs(UnmanagedType.IUnknown)] out object ppv);
        }

        [ComImport, Guid("85CB6900-4D95-11CF-960C-0080C7F4EE85"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
        private interface IShellWindows
        {
            void _VtblGap1_8();
            [return: MarshalAs(UnmanagedType.IDispatch)]
            object FindWindowSW(ref object pvarLoc, ref object pvarLocRoot, int swClass, out int phwnd, int swfwOptions);
        }

        [ComImport, Guid("E7A1AF80-4D96-11CF-960C-0080C7F4EE85"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
        private interface IShellFolderViewDual
        {
            object Application { [return: MarshalAs(UnmanagedType.IDispatch)] get; }
        }

        [ComImport, Guid("A4C6892C-3BA9-11D2-9DEA-00C04FB16162"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
        private interface IShellDispatch2
        {
            void _VtblGap1_24();
            [PreserveSig]
            int ShellExecute(string file, object arguments, object directory, object operation, object show);
        }

        public static bool Start(string executable)
        {
            if (string.IsNullOrEmpty(executable) || !File.Exists(executable))
            {
                return false;
            }
            string directoryName;
            try
            {
                directoryName = Path.GetDirectoryName(executable);
            }
            catch
            {
                return false;
            }
            if (StartWithShellCom(executable, directoryName))
            {
                return true;
            }
            return StartViaExplorer(executable);
        }

        private static bool StartWithShellCom(string executable, string workingDirectory)
        {
            if (Thread.CurrentThread.GetApartmentState() == ApartmentState.STA)
            {
                return ExecuteViaShellCom(executable, workingDirectory);
            }
            bool launched = false;
            Thread staThread = new Thread((ThreadStart)delegate
            {
                launched = ExecuteViaShellCom(executable, workingDirectory);
            });
            staThread.IsBackground = true;
            staThread.SetApartmentState(ApartmentState.STA);
            staThread.Start();
            if (!staThread.Join(5000))
            {
                return false;
            }
            return launched;
        }

        private static bool ExecuteViaShellCom(string executable, string workingDirectory)
        {
            object shellWindowsObj = null;
            object desktopObj = null;
            object browserObj = null;
            IShellView shellView = null;
            object folderViewObj = null;
            object shellDispatchObj = null;
            try
            {
                Type shellWindowsType = Type.GetTypeFromCLSID(ClsidShellWindows);
                if (shellWindowsType == null)
                {
                    return false;
                }
                shellWindowsObj = Activator.CreateInstance(shellWindowsType);
                IShellWindows shellWindows = shellWindowsObj as IShellWindows;
                if (shellWindows == null)
                {
                    return false;
                }
                object empty = Missing.Value;
                int hwnd;
                desktopObj = shellWindows.FindWindowSW(ref empty, ref empty, SwcDesktop, out hwnd, SwfoNeedDispatch);
                IServiceProvider serviceProvider = desktopObj as IServiceProvider;
                if (serviceProvider == null)
                {
                    return false;
                }
                Guid sid = SidTopLevelBrowser;
                Guid iidBrowser = IidShellBrowser;
                if (serviceProvider.QueryService(ref sid, ref iidBrowser, out browserObj) < 0 || browserObj == null)
                {
                    return false;
                }
                IShellBrowser browser = browserObj as IShellBrowser;
                if (browser == null || browser.QueryActiveShellView(out shellView) < 0 || shellView == null)
                {
                    return false;
                }
                Guid iidDisp = IidDispatch;
                if (shellView.GetItemObject(SvgioBackground, ref iidDisp, out folderViewObj) < 0 || folderViewObj == null)
                {
                    return false;
                }
                IShellFolderViewDual folderView = folderViewObj as IShellFolderViewDual;
                if (folderView == null)
                {
                    return false;
                }
                shellDispatchObj = folderView.Application;
                IShellDispatch2 shellDispatch = shellDispatchObj as IShellDispatch2;
                if (shellDispatch == null)
                {
                    return false;
                }
                return shellDispatch.ShellExecute(executable, "", workingDirectory ?? "", "open", SwShowNormal) >= 0;
            }
            catch
            {
                return false;
            }
            finally
            {
                ReleaseCom(shellDispatchObj);
                ReleaseCom(folderViewObj);
                ReleaseCom(shellView);
                ReleaseCom(browserObj);
                ReleaseCom(desktopObj);
                ReleaseCom(shellWindowsObj);
            }
        }

        private static void ReleaseCom(object comObject)
        {
            if (comObject != null && Marshal.IsComObject(comObject))
            {
                try
                {
                    Marshal.ReleaseComObject(comObject);
                }
                catch
                {
                }
            }
        }

        private static bool StartViaExplorer(string executable)
        {
            try
            {
                string fileNameValue = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
                if (!File.Exists(fileNameValue))
                {
                    return false;
                }
                ProcessStartInfo processStartInfo = new ProcessStartInfo();
                processStartInfo.FileName = fileNameValue;
                processStartInfo.Arguments = "\"" + executable + "\"";
                processStartInfo.UseShellExecute = false;
                processStartInfo.CreateNoWindow = true;
                Process process = Process.Start(processStartInfo);
                if (process == null)
                {
                    return false;
                }
                process.Dispose();
                return true;
            }
            catch
            {
                return false;
            }
        }
    }
}
