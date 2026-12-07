using System.Drawing;
using System.Globalization;
using BatteryCPUMonitor.Metrics;

namespace BatteryCPUMonitor;

/// <summary>懸停提示卡片中的一列程序資訊。</summary>
internal readonly record struct ProcessTooltipRow(
    string Name,
    string Value,
    Level Level,
    double? Ratio);

/// <summary>懸停提示卡片的完整資料模型（純資料，不碰畫面）。</summary>
internal sealed record ProcessTooltipModel(
    string Title,
    string Summary,
    IReadOnlyList<ProcessTooltipRow> CpuRows,
    IReadOnlyList<ProcessTooltipRow> MemoryRows,
    string Footer);

/// <summary>組裝懸停提示卡片顯示內容。純計算，不碰系統 API。</summary>
internal static class ProcessTooltipContent
{
    private const int MaxEntries = 5;
    private const int MaxTooltipNameChars = 24;

    public static ProcessTooltipModel Build(MetricsSnapshot snapshot, bool taskbarMode, bool clickThrough = false)
    {
        string summary = $"CPU {BarContent.Percent(snapshot.CpuPercent)} · RAM {BarContent.Percent(snapshot.RamPercent)}";

        TopProcessesSnapshot? top = snapshot.TopProcesses;
        ProcessTooltipRow[] cpuRows = top is null
            ? []
            : top.TopCpu
                .Take(MaxEntries)
                .Select(p => new ProcessTooltipRow(
                    Name: ProcessNameFormat.FormatTooltipName(p.Name, p.InstanceCount, MaxTooltipNameChars),
                    Value: FormatCpu(p.CpuPercent),
                    Level: Thresholds.ForCpu(p.CpuPercent),
                    Ratio: BarContent.PercentRatio(p.CpuPercent)))
                .ToArray();

        ProcessTooltipRow[] memRows = top is null
            ? []
            : top.TopMemory
                .Take(MaxEntries)
                .Select(p => new ProcessTooltipRow(
                    Name: ProcessNameFormat.FormatTooltipName(p.Name, p.InstanceCount, MaxTooltipNameChars),
                    Value: FormatMemory(p.MemoryBytes, p.MemoryPercent),
                    Level: Level.Info,
                    Ratio: BarContent.PercentRatio(p.MemoryPercent)))
                .ToArray();

        string footer = clickThrough
            ? "滑鼠穿透中 · 請從系統匣開啟選單"
            : taskbarMode ? "右鍵開啟選單" : "左鍵拖曳 · 右鍵開啟選單";
        return new ProcessTooltipModel("最佔資源程序", summary, cpuRows, memRows, footer);
    }

    private static string FormatCpu(double? cpuPercent) =>
        cpuPercent is double value && double.IsFinite(value)
            ? value.ToString("0.0", CultureInfo.InvariantCulture) + "%"
            : "--";

    private static string FormatMemory(long bytes, double? memoryPercent)
    {
        string size = ByteRate.Format(bytes);
        if (memoryPercent is double pct && double.IsFinite(pct))
        {
            return $"{size} ({Math.Round(pct, MidpointRounding.AwayFromZero).ToString("0", CultureInfo.InvariantCulture)}%)";
        }

        return size;
    }
}

/// <summary>計算懸停提示卡片在螢幕上的位置，避開錨點並夾限在螢幕範圍內。純計算，不碰畫面。</summary>
internal static class ProcessTooltipPlacement
{
    public static Point Compute(Rectangle anchorBounds, Size tooltipSize, Rectangle screenBounds, int dpi)
    {
        int gap = BarRenderer.Scale(6, dpi);
        int margin = BarRenderer.Scale(8, dpi);

        int anchorMidY = anchorBounds.Top + anchorBounds.Height / 2;
        int screenMidY = screenBounds.Top + screenBounds.Height / 2;
        bool placeAbove = anchorMidY >= screenMidY;

        int rawY = placeAbove
            ? anchorBounds.Top - gap - tooltipSize.Height
            : anchorBounds.Bottom + gap;
        int rawX = anchorBounds.Left + (anchorBounds.Width - tooltipSize.Width) / 2;

        int minX = screenBounds.Left + margin;
        int maxX = Math.Max(minX, screenBounds.Right - margin - tooltipSize.Width);
        int minY = screenBounds.Top + margin;
        int maxY = Math.Max(minY, screenBounds.Bottom - margin - tooltipSize.Height);

        return new Point(
            Math.Clamp(rawX, minX, maxX),
            Math.Clamp(rawY, minY, maxY));
    }
}
