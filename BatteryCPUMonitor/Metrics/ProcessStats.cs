namespace BatteryCPUMonitor.Metrics;

/// <summary>單一程序在某一時刻的原始取樣資料。</summary>
internal readonly record struct RawProcessSample(
    long Pid,
    long CreateTime,
    string ImageName,
    long CpuTimeTicks,
    long MemoryBytes);

/// <summary>依程序名稱彙總後的資源使用統計。</summary>
internal readonly record struct ProcessUsage(
    string Name,
    double? CpuPercent,
    long MemoryBytes,
    double? MemoryPercent,
    int InstanceCount);

/// <summary>最佔資源的程序排行快照。</summary>
internal sealed record TopProcessesSnapshot(
    IReadOnlyList<ProcessUsage> TopCpu,
    IReadOnlyList<ProcessUsage> TopMemory)
{
    public ProcessUsage? HighestCpu => TopCpu.Count > 0 ? TopCpu[0] : null;

    public ProcessUsage? HighestMemory => TopMemory.Count > 0 ? TopMemory[0] : null;
}

/// <summary>程序名稱正規化與顯示截斷規則（純計算）。</summary>
internal static class ProcessNameFormat
{
    /// <summary>去除前後空白與結尾「.exe」（不分大小寫），無效或空白名稱回傳空字串。</summary>
    public static string Normalize(string? imageName)
    {
        if (string.IsNullOrWhiteSpace(imageName))
        {
            return string.Empty;
        }

        string trimmed = imageName.Trim();
        if (trimmed.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            trimmed = trimmed[..^4].TrimEnd();
        }

        return trimmed;
    }

    /// <summary>超過 <paramref name="maxChars"/> 時截斷並加上「…」。</summary>
    public static string Truncate(string name, int maxChars)
    {
        if (string.IsNullOrEmpty(name) || maxChars <= 0)
        {
            return string.Empty;
        }

        if (name.Length <= maxChars)
        {
            return name;
        }

        return maxChars == 1 ? "…" : string.Concat(name.AsSpan(0, maxChars - 1), "…");
    }

    /// <summary>格式化提示卡片上的程序名稱，多個同名程序時附上執行個體數量。</summary>
    public static string FormatTooltipName(string name, int instanceCount, int maxNameChars = 24)
    {
        string truncated = Truncate(name, maxNameChars);
        return instanceCount > 1 ? $"{truncated} ({instanceCount})" : truncated;
    }
}

/// <summary>從前後兩次程序快照計算 CPU 與記憶體排行。純計算，不碰系統 API。</summary>
internal static class ProcessRanking
{
    private static readonly HashSet<string> ExcludedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "Memory Compression",
    };

    private static bool IsExcluded(string normalizedName) => ExcludedNames.Contains(normalizedName);

    private sealed class GroupAccumulator(string displayName)
    {
        public string DisplayName { get; } = displayName;
        public long DeltaTicks;
        public long MemoryBytes;
        public int InstanceCount;
    }

    public static TopProcessesSnapshot? Compute(
        IReadOnlyList<RawProcessSample>? previous,
        IReadOnlyList<RawProcessSample> current,
        long? previousSampleFileTime,
        ulong totalPhysicalMemoryBytes,
        long? wallElapsedTicks = null,
        int processorCount = 1,
        int maxEntries = 5)
    {
        if (current.Count == 0 || maxEntries <= 0)
        {
            return null;
        }

        int effectiveProcessors = Math.Max(1, processorCount);
        long? maxWallCpuTicks = wallElapsedTicks is long wt && wt > 0
            ? (wt <= long.MaxValue / effectiveProcessors ? wt * effectiveProcessors : long.MaxValue)
            : null;

        Dictionary<(long Pid, long CreateTime), long>? prevMap = null;
        if (previous is not null && previous.Count > 0)
        {
            prevMap = new Dictionary<(long Pid, long CreateTime), long>(previous.Count);
            foreach (RawProcessSample p in previous)
            {
                prevMap[(p.Pid, p.CreateTime)] = p.CpuTimeTicks;
            }
        }

        var groups = new Dictionary<string, GroupAccumulator>(StringComparer.OrdinalIgnoreCase);
        long totalAllProcDelta = 0;

        foreach (RawProcessSample cur in current)
        {
            long delta = 0;
            if (prevMap is not null && prevMap.TryGetValue((cur.Pid, cur.CreateTime), out long prevTicks))
            {
                delta = Math.Max(0L, cur.CpuTimeTicks - prevTicks);
            }
            else if (previous is not null && previousSampleFileTime is long prevTime && cur.CreateTime >= prevTime && cur.Pid != 0)
            {
                long rawDelta = Math.Max(0L, cur.CpuTimeTicks);
                delta = maxWallCpuTicks is long cap ? Math.Min(rawDelta, cap) : rawDelta;
            }

            totalAllProcDelta += delta;

            if (cur.Pid == 0)
            {
                continue;
            }

            string normalized = ProcessNameFormat.Normalize(cur.ImageName);
            if (normalized.Length == 0 || IsExcluded(normalized))
            {
                continue;
            }

            if (!groups.TryGetValue(normalized, out GroupAccumulator? acc))
            {
                acc = new GroupAccumulator(normalized);
                groups[normalized] = acc;
            }

            acc.DeltaTicks += delta;
            acc.MemoryBytes += Math.Max(0L, cur.MemoryBytes);
            acc.InstanceCount++;
        }

        if (groups.Count == 0)
        {
            return null;
        }

        long? denom = null;
        if (previous is not null)
        {
            long candidate = Math.Max(totalAllProcDelta, maxWallCpuTicks ?? 0);
            if (candidate > 0)
            {
                denom = candidate;
            }
        }

        var usages = new List<ProcessUsage>(groups.Count);
        foreach (GroupAccumulator g in groups.Values)
        {
            double? cpuPct = denom is long d
                ? Math.Clamp(g.DeltaTicks * 100.0 / d, 0.0, 100.0)
                : null;
            double? memPct = totalPhysicalMemoryBytes > 0
                ? Math.Clamp(g.MemoryBytes * 100.0 / totalPhysicalMemoryBytes, 0.0, 100.0)
                : null;

            usages.Add(new ProcessUsage(g.DisplayName, cpuPct, g.MemoryBytes, memPct, g.InstanceCount));
        }

        IReadOnlyList<ProcessUsage> topCpu = denom is not null
            ? usages
                .OrderByDescending(u => u.CpuPercent ?? 0.0)
                .ThenByDescending(u => u.MemoryBytes)
                .ThenBy(u => u.Name, StringComparer.OrdinalIgnoreCase)
                .Take(maxEntries)
                .ToArray()
            : [];

        IReadOnlyList<ProcessUsage> topMemory = usages
            .Where(u => u.MemoryBytes > 0)
            .OrderByDescending(u => u.MemoryBytes)
            .ThenBy(u => u.Name, StringComparer.OrdinalIgnoreCase)
            .Take(maxEntries)
            .ToArray();

        return topCpu.Count == 0 && topMemory.Count == 0
            ? null
            : new TopProcessesSnapshot(topCpu, topMemory);
    }
}
