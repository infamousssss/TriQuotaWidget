using System;
using System.IO;
using System.Text;
using System.Runtime.InteropServices;

namespace TriQuotaWidget
{
    internal static class Win32Helper
    {
        private const int StdOutputHandle = -11;
        private const int StdErrorHandle = -12;
        private const uint FileTypeUnknown = 0x0000;
        private static readonly IntPtr InvalidHandleValue = new IntPtr(-1);
        private static readonly IntPtr TopmostWindow = new IntPtr(-1);
        private static readonly IntPtr NotTopmostWindow = new IntPtr(-2);
        private const uint KeepWindowBoundsAndFocus = 0x0001 | 0x0002 | 0x0010 | 0x0200;
        internal const int WmActivateApp = 0x001C;
        internal const int WmWindowPosChanging = 0x0046;
        internal const int WmDisplayChange = 0x007E;

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool AttachConsole(int dwProcessId);

        [DllImport("kernel32.dll")]
        private static extern IntPtr GetConsoleWindow();

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr GetStdHandle(int nStdHandle);

        [DllImport("kernel32.dll")]
        private static extern uint GetFileType(IntPtr hFile);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool DestroyIcon(IntPtr hIcon);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool SetWindowPos(IntPtr window, IntPtr insertAfter,
            int x, int y, int width, int height, uint flags);

        public static void SetWindowTopmost(IntPtr window, bool topmost)
        {
            if (window != IntPtr.Zero)
            {
                SetWindowPos(window, topmost ? TopmostWindow : NotTopmostWindow, 0, 0, 0, 0, KeepWindowBoundsAndFocus);
            }
        }

        private static bool IsUsableHandle(IntPtr handle)
        {
            if (handle == IntPtr.Zero || handle == InvalidHandleValue)
            {
                return false;
            }
            try
            {
                return GetFileType(handle) != FileTypeUnknown;
            }
            catch (Exception)
            {
                return false;
            }
        }

        public static void EnsureConsoleOutput()
        {
            try
            {
                IntPtr outHandle = GetStdHandle(StdOutputHandle);
                if (!IsUsableHandle(outHandle))
                {
                    if (GetConsoleWindow() == IntPtr.Zero)
                    {
                        AttachConsole(-1);
                    }
                    try
                    {
                        Stream stdout = Console.OpenStandardOutput();
                        if (stdout != null)
                        {
                            StreamWriter writer = new StreamWriter(stdout, new UTF8Encoding(false));
                            writer.AutoFlush = true;
                            Console.SetOut(writer);
                        }
                    }
                    catch (Exception)
                    {
                        // Keep the default writer if reopening the console stream fails.
                    }
                    try
                    {
                        Stream stderr = Console.OpenStandardError();
                        if (stderr != null)
                        {
                            StreamWriter writer = new StreamWriter(stderr, new UTF8Encoding(false));
                            writer.AutoFlush = true;
                            Console.SetError(writer);
                        }
                    }
                    catch (Exception)
                    {
                        // Keep the default writer if reopening the console stream fails.
                    }
                }
                try
                {
                    Console.OutputEncoding = new UTF8Encoding(false);
                }
                catch (Exception)
                {
                    // Console encoding is best effort.
                }
            }
            catch (Exception)
            {
                // Console attachment is best effort.
            }
        }

        public static void DestroyIconHandle(IntPtr hIcon)
        {
            try
            {
                if (hIcon != IntPtr.Zero)
                {
                    DestroyIcon(hIcon);
                }
            }
            catch (Exception)
            {
                // Icon handle cleanup is best effort.
            }
        }
    }
}
