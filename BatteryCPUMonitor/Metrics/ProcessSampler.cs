using System.Diagnostics;
using System.Runtime.InteropServices;

namespace BatteryCPUMonitor.Metrics;

/// <summary>
/// 透過 <c>NtQuerySystemInformation(SystemProcessInformation)</c> 一次取得所有程序的 CPU 時間與私人工作集記憶體，
/// 全程不需要系統管理員權限，並重複使用緩衝區以維持極低的 CPU 與配置開銷。
/// </summary>
internal sealed class ProcessSampler : IDisposable
{
    private const int SystemProcessInformation = 5;
    private const int StatusInfoLengthMismatch = unchecked((int)0xC0000004);
    private const int StatusBufferTooSmall = unchecked((int)0xC0000023);
    private const int InitialBufferSize = 256 * 1024;
    private const int MaxBufferSize = 64 * 1024 * 1024;
    private const int MaxResizeAttempts = 5;

    private IntPtr _buffer;
    private int _bufferSize;
    private bool _disposed;

    private IReadOnlyList<RawProcessSample>? _previous;
    private long? _previousSampleFileTime;
    private long? _previousStopwatchTimestamp;
    private TopProcessesSnapshot? _lastSnapshot;
    private bool _hasCpuData;

    public TopProcessesSnapshot? Sample(ulong totalPhysicalMemoryBytes, TimeSpan minInterval = default)
    {
        if (_disposed || !OperatingSystem.IsWindows())
        {
            return null;
        }

        if (_hasCpuData
            && minInterval > TimeSpan.Zero
            && _previousStopwatchTimestamp is long prevStamp
            && Stopwatch.GetElapsedTime(prevStamp) < minInterval)
        {
            return _lastSnapshot;
        }

        IReadOnlyList<RawProcessSample>? current = QueryProcesses();
        if (current is null)
        {
            return null;
        }

        long nowTimestamp = Stopwatch.GetTimestamp();
        long nowFileTime = DateTime.UtcNow.ToFileTimeUtc();
        long? wallElapsedTicks = _previousStopwatchTimestamp is long stamp && nowTimestamp > stamp
            ? (long)Math.Round((nowTimestamp - stamp) * (10_000_000.0 / Stopwatch.Frequency))
            : null;

        TopProcessesSnapshot? snapshot = ProcessRanking.Compute(
            _previous,
            current,
            _previousSampleFileTime,
            totalPhysicalMemoryBytes,
            wallElapsedTicks,
            Environment.ProcessorCount);

        _previous = current;
        _previousSampleFileTime = nowFileTime;
        _previousStopwatchTimestamp = nowTimestamp;
        _lastSnapshot = snapshot;
        _hasCpuData = snapshot?.TopCpu.Count > 0;
        return snapshot;
    }

    public void Reset()
    {
        _previous = null;
        _previousSampleFileTime = null;
        _previousStopwatchTimestamp = null;
        _lastSnapshot = null;
        _hasCpuData = false;
    }

    public void Dispose()
    {
        _disposed = true;
        if (_buffer != IntPtr.Zero)
        {
            Marshal.FreeHGlobal(_buffer);
            _buffer = IntPtr.Zero;
            _bufferSize = 0;
        }
    }

    private IReadOnlyList<RawProcessSample>? QueryProcesses()
    {
        try
        {
            if (_buffer == IntPtr.Zero)
            {
                _bufferSize = InitialBufferSize;
                _buffer = Marshal.AllocHGlobal(_bufferSize);
            }

            int returnedLength = 0;
            for (int attempt = 0; attempt < MaxResizeAttempts; attempt++)
            {
                int status = NtQuerySystemInformation(SystemProcessInformation, _buffer, _bufferSize, out returnedLength);
                if (status >= 0)
                {
                    return ParseBuffer(_buffer, returnedLength > 0 ? Math.Min(returnedLength, _bufferSize) : _bufferSize);
                }

                if (status != StatusInfoLengthMismatch && status != StatusBufferTooSmall)
                {
                    return null;
                }

                int nextSize = returnedLength > _bufferSize
                    ? returnedLength + 64 * 1024
                    : _bufferSize * 2;
                if (nextSize <= _bufferSize || nextSize > MaxBufferSize)
                {
                    return null;
                }

                Marshal.FreeHGlobal(_buffer);
                _buffer = IntPtr.Zero;
                _bufferSize = nextSize;
                _buffer = Marshal.AllocHGlobal(_bufferSize);
            }

            return null;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return null;
        }
    }

    private static IReadOnlyList<RawProcessSample> ParseBuffer(IntPtr buffer, int bufferLength)
    {
        int structSize = Marshal.SizeOf<SYSTEM_PROCESS_INFORMATION>();
        long bufferStart = buffer.ToInt64();
        long bufferEnd = bufferStart + bufferLength;

        var samples = new List<RawProcessSample>(128);
        int offset = 0;

        while (offset >= 0 && offset + structSize <= bufferLength)
        {
            IntPtr entryPtr = buffer + offset;
            SYSTEM_PROCESS_INFORMATION info = Marshal.PtrToStructure<SYSTEM_PROCESS_INFORMATION>(entryPtr);

            string imageName = string.Empty;
            if (info.ImageName.Buffer != IntPtr.Zero && info.ImageName.Length >= 2)
            {
                long nameStart = info.ImageName.Buffer.ToInt64();
                long nameEnd = nameStart + info.ImageName.Length;
                if (nameStart >= bufferStart && nameEnd <= bufferEnd)
                {
                    imageName = Marshal.PtrToStringUni(info.ImageName.Buffer, info.ImageName.Length / 2) ?? string.Empty;
                }
            }

            long cpuTicks = info.KernelTime + info.UserTime;
            long workingSet = info.WorkingSetSize <= long.MaxValue ? (long)info.WorkingSetSize : long.MaxValue;
            long memoryBytes = info.WorkingSetPrivateSize > 0 ? info.WorkingSetPrivateSize : Math.Max(0L, workingSet);

            samples.Add(new RawProcessSample(
                Pid: info.UniqueProcessId.ToInt64(),
                CreateTime: info.CreateTime,
                ImageName: imageName,
                CpuTimeTicks: cpuTicks,
                MemoryBytes: memoryBytes));

            if (info.NextEntryOffset == 0 || info.NextEntryOffset < (uint)structSize)
            {
                break;
            }

            long nextOffset = offset + (long)info.NextEntryOffset;
            if (nextOffset > int.MaxValue || nextOffset + structSize > bufferLength)
            {
                break;
            }

            offset = (int)nextOffset;
        }

        return samples;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct UNICODE_STRING
    {
        public ushort Length;
        public ushort MaximumLength;
        public IntPtr Buffer;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SYSTEM_PROCESS_INFORMATION
    {
        public uint NextEntryOffset;
        public uint NumberOfThreads;
        public long WorkingSetPrivateSize;
        public uint HardFaultCount;
        public uint NumberOfThreadsHighWatermark;
        public ulong CycleTime;
        public long CreateTime;
        public long UserTime;
        public long KernelTime;
        public UNICODE_STRING ImageName;
        public int BasePriority;
        public IntPtr UniqueProcessId;
        public IntPtr InheritedFromUniqueProcessId;
        public uint HandleCount;
        public uint SessionId;
        public UIntPtr UniqueProcessKey;
        public UIntPtr PeakVirtualSize;
        public UIntPtr VirtualSize;
        public uint PageFaultCount;
        public UIntPtr PeakWorkingSetSize;
        public UIntPtr WorkingSetSize;
    }

    [DllImport("ntdll.dll", ExactSpelling = true)]
    private static extern int NtQuerySystemInformation(
        int systemInformationClass,
        IntPtr systemInformation,
        int systemInformationLength,
        out int returnLength);
}
