using System.Runtime.InteropServices;

namespace LocalPulse.Core.Collection;

/// <summary>
/// Minimal, read-only P/Invoke surface for physical and committed memory.
/// GlobalMemoryStatusEx gives physical totals/available; GetPerformanceInfo gives
/// commit totals and limit in pages (plan 2.2). Both are query-only and need no
/// elevation.
/// </summary>
internal static class NativeMemory
{
    [StructLayout(LayoutKind.Sequential)]
    private struct MEMORYSTATUSEX
    {
        public uint dwLength;
        public uint dwMemoryLoad;
        public ulong ullTotalPhys;
        public ulong ullAvailPhys;
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PERFORMANCE_INFORMATION
    {
        public uint cb;
        public UIntPtr CommitTotal;
        public UIntPtr CommitLimit;
        public UIntPtr CommitPeak;
        public UIntPtr PhysicalTotal;
        public UIntPtr PhysicalAvailable;
        public UIntPtr SystemCache;
        public UIntPtr KernelTotal;
        public UIntPtr KernelPaged;
        public UIntPtr KernelNonpaged;
        public UIntPtr PageSize;
        public uint HandleCount;
        public uint ProcessCount;
        public uint ThreadCount;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);

    [DllImport("psapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetPerformanceInfo(ref PERFORMANCE_INFORMATION pPerformanceInformation, uint cb);

    public readonly record struct PhysicalMemory(ulong TotalBytes, ulong AvailableBytes);

    public readonly record struct CommitMemory(ulong CommitTotalBytes, ulong CommitLimitBytes);

    /// <summary>Physical total/available bytes, or null if the query failed.</summary>
    public static PhysicalMemory? QueryPhysical()
    {
        var status = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
        if (!GlobalMemoryStatusEx(ref status)) return null;
        return new PhysicalMemory(status.ullTotalPhys, status.ullAvailPhys);
    }

    /// <summary>Committed bytes and the commit limit, or null if the query failed.</summary>
    public static CommitMemory? QueryCommit()
    {
        var info = new PERFORMANCE_INFORMATION { cb = (uint)Marshal.SizeOf<PERFORMANCE_INFORMATION>() };
        if (!GetPerformanceInfo(ref info, info.cb)) return null;
        ulong page = (ulong)info.PageSize;
        return new CommitMemory((ulong)info.CommitTotal * page, (ulong)info.CommitLimit * page);
    }
}
