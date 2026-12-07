using System.Runtime.InteropServices;

namespace BatteryCPUMonitor.Metrics;

/// <summary>實體記憶體使用率與總容量快照。</summary>
internal readonly record struct MemorySnapshot(double? UsedPercent, ulong TotalPhysicalBytes);

/// <summary>讀取實體記憶體使用率。不需要系統管理員權限。</summary>
internal static class MemoryReader
{
    /// <summary>回傳實體記憶體使用率（0–100）與總實體記憶體位元組數。</summary>
    public static MemorySnapshot ReadSnapshot()
    {
        var status = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
        return GlobalMemoryStatusEx(ref status)
            ? new MemorySnapshot(MemoryMath.UsedPercent(status.ullTotalPhys, status.ullAvailPhys), status.ullTotalPhys)
            : default;
    }

    /// <summary>回傳 0–100；讀取失敗時回傳 null。</summary>
    public static double? ReadUsedPercent() => ReadSnapshot().UsedPercent;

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

    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX buffer);
}

internal static class MemoryMath
{
    /// <summary>已使用比例 = (總量 − 可用量) ÷ 總量。</summary>
    public static double? UsedPercent(ulong totalBytes, ulong availableBytes)
    {
        if (totalBytes == 0)
        {
            return null;
        }

        if (availableBytes >= totalBytes)
        {
            return 0;
        }

        return (totalBytes - availableBytes) * 100.0 / totalBytes;
    }
}
