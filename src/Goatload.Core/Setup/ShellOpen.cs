using System.ComponentModel;
using System.Runtime.InteropServices;

namespace Goatload.Core.Setup;

/// <summary>
/// Opens a file or folder with its default program: Goatload itself never adds it to Recent or logs the launch
/// (the program that opens it may still keep its own recent list).
/// </summary>
public static class ShellOpen
{
    // SEE_MASK_NOASYNC | SEE_MASK_FLAG_NO_UI; never SEE_MASK_FLAG_LOG_USAGE (0x04000000): it counts the launch in
    // Windows usage tracking, a trace the spec's "no traces" rule leaves out.
    public const uint Mask = 0x00000100 | 0x00000400;

    public static void Open(string path)
    {
        var info = new ShellExecuteInfo
        {
            cbSize = (uint)Marshal.SizeOf<ShellExecuteInfo>(),
            fMask = Mask,
            lpFile = path,
            nShow = 1, // SW_SHOWNORMAL
        };
        // The message stays generic: the path may be a private file's.
        if (!ShellExecuteExW(ref info)) throw new Win32Exception(Marshal.GetLastWin32Error(), "Windows couldn't open it.");
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ShellExecuteInfo
    {
        public uint cbSize;
        public uint fMask;
        public IntPtr hwnd;
        public string? lpVerb;
        public string lpFile;
        public string? lpParameters;
        public string? lpDirectory;
        public int nShow;
        public IntPtr hInstApp;
        public IntPtr lpIDList;
        public string? lpClass;
        public IntPtr hkeyClass;
        public uint dwHotKey;
        public IntPtr hIconOrMonitor;
        public IntPtr hProcess;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool ShellExecuteExW(ref ShellExecuteInfo info);
}
