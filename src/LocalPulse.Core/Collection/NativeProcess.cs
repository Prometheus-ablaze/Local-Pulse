using System.Runtime.InteropServices;
using System.Text;

namespace LocalPulse.Core.Collection;

/// <summary>
/// Read-only lookup of a process's executable path. Asks only for
/// PROCESS_QUERY_LIMITED_INFORMATION, so it also works for many processes where
/// <c>Process.MainModule</c> is denied, and it does not enumerate the target's modules.
/// </summary>
internal static class NativeProcess
{
    private const uint QueryLimitedInformation = 0x1000;

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, int pid);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode, EntryPoint = "QueryFullProcessImageNameW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryFullProcessImageName(IntPtr process, uint flags, StringBuilder name, ref uint size);

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr handle);

    /// <summary>Full image path, or null when Windows won't share it.</summary>
    public static string? TryGetImagePath(int pid)
    {
        IntPtr handle = OpenProcess(QueryLimitedInformation, false, pid);
        if (handle == IntPtr.Zero) return null;
        try
        {
            var buffer = new StringBuilder(1024);
            uint size = (uint)buffer.Capacity;
            return QueryFullProcessImageName(handle, 0, buffer, ref size) && size > 0 ? buffer.ToString() : null;
        }
        finally { CloseHandle(handle); }
    }
}
