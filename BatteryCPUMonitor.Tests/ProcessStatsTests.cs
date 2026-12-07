using System.Drawing;
using BatteryCPUMonitor.Metrics;
using Xunit;

namespace BatteryCPUMonitor.Tests;

public class ProcessStatsTests
{
    private const long Mb = 1024L * 1024;
    private const long Gb = 1024L * Mb;

    [Theory]
    [InlineData("chrome.exe", "chrome")]
    [InlineData("  Code.EXE  ", "Code")]
    [InlineData("svchost", "svchost")]
    [InlineData(".exe", "")]
    [InlineData("   ", "")]
    [InlineData(null, "")]
    public void 程序名稱正規化_去除副檔名與空白(string? raw, string expected)
    {
        Assert.Equal(expected, ProcessNameFormat.Normalize(raw));
    }

    [Theory]
    [InlineData("chrome", 10, "chrome")]
    [InlineData("Antigravity", 10, "Antigravi…")]
    [InlineData("VisualStudio", 8, "VisualS…")]
    [InlineData("abc", 1, "…")]
    [InlineData("", 10, "")]
    public void 程序名稱截斷_超過上限補省略號(string name, int maxChars, string expected)
    {
        Assert.Equal(expected, ProcessNameFormat.Truncate(name, maxChars));
    }

    [Fact]
    public void 提示名稱格式化_多執行個體附上數量()
    {
        Assert.Equal("chrome (5)", ProcessNameFormat.FormatTooltipName("chrome", 5));
        Assert.Equal("Code", ProcessNameFormat.FormatTooltipName("Code", 1));
    }

    [Fact]
    public void 首次取樣只有記憶體排行_CPU排行為空()
    {
        var current = new[]
        {
            new RawProcessSample(0, 0, "System Idle Process", 10_000_000, 0),
            new RawProcessSample(100, 10, "chrome.exe", 500_000, 400 * Mb),
            new RawProcessSample(200, 20, "Code.exe", 300_000, 900 * Mb),
        };

        TopProcessesSnapshot? result = ProcessRanking.Compute(
            previous: null,
            current: current,
            previousSampleFileTime: null,
            totalPhysicalMemoryBytes: 16UL * (ulong)Gb);

        Assert.NotNull(result);
        Assert.Empty(result.TopCpu);
        Assert.Equal(2, result.TopMemory.Count);
        Assert.Equal("Code", result.HighestMemory!.Value.Name);
        Assert.Equal(900 * Mb, result.HighestMemory.Value.MemoryBytes);
    }

    [Fact]
    public void 同名多程序彙總_包含Idle時間分母與排除Idle本身()
    {
        var prev = new[]
        {
            new RawProcessSample(0, 0, "System Idle Process", 1000, 0),
            new RawProcessSample(10, 1, "chrome.exe", 100, 100 * Mb),
            new RawProcessSample(11, 2, "Chrome.EXE", 200, 250 * Mb),
            new RawProcessSample(20, 3, "Code.exe", 50, 500 * Mb),
        };

        // 總 delta = Idle(5500) + chrome1(1500) + chrome2(1000) + Code(2000) = 10000
        // chrome 總佔 2500/10000 = 25%，Code 總佔 2000/10000 = 20%
        var cur = new[]
        {
            new RawProcessSample(0, 0, "System Idle Process", 6500, 0),
            new RawProcessSample(10, 1, "chrome.exe", 1600, 150 * Mb),
            new RawProcessSample(11, 2, "Chrome.EXE", 1200, 300 * Mb),
            new RawProcessSample(20, 3, "Code.exe", 2050, 600 * Mb),
        };

        TopProcessesSnapshot? result = ProcessRanking.Compute(
            previous: prev,
            current: cur,
            previousSampleFileTime: 100,
            totalPhysicalMemoryBytes: 16UL * (ulong)Gb,
            wallElapsedTicks: 10_000,
            processorCount: 1);

        Assert.NotNull(result);
        Assert.Equal(2, result.TopCpu.Count);
        Assert.Equal("chrome", result.TopCpu[0].Name);
        Assert.Equal(25.0, result.TopCpu[0].CpuPercent!.Value, precision: 2);
        Assert.Equal(450 * Mb, result.TopCpu[0].MemoryBytes);
        Assert.Equal(2, result.TopCpu[0].InstanceCount);

        Assert.Equal("Code", result.TopCpu[1].Name);
        Assert.Equal(20.0, result.TopCpu[1].CpuPercent!.Value, precision: 2);

        Assert.Equal("Code", result.HighestMemory!.Value.Name);
        Assert.Equal(600 * Mb, result.HighestMemory.Value.MemoryBytes);
    }

    [Fact]
    public void PID重用與新程序處理_不會負數或錯減舊程序時間()
    {
        var prev = new[]
        {
            new RawProcessSample(0, 0, "System Idle Process", 1000, 0),
            new RawProcessSample(50, 100, "old.exe", 999_999, 50 * Mb),
        };

        // PID 50 被新程序重用（CreateTime 較新），不應減去舊的 999_999
        var cur = new[]
        {
            new RawProcessSample(0, 0, "System Idle Process", 7000, 0),
            new RawProcessSample(50, 250, "newapp.exe", 4000, 100 * Mb),
        };

        TopProcessesSnapshot? result = ProcessRanking.Compute(
            previous: prev,
            current: cur,
            previousSampleFileTime: 200,
            totalPhysicalMemoryBytes: 8UL * (ulong)Gb,
            wallElapsedTicks: 10_000,
            processorCount: 1);

        Assert.NotNull(result);
        ProcessUsage top = Assert.Single(result.TopCpu);
        Assert.Equal("newapp", top.Name);
        Assert.Equal(40.0, top.CpuPercent!.Value, precision: 2);
    }

    [Fact]
    public void 排行最多回傳指定筆數()
    {
        var prev = Enumerable.Range(1, 8)
            .Select(i => new RawProcessSample(i, 10, $"app{i}.exe", 0, i * 10 * Mb))
            .ToArray();
        var cur = Enumerable.Range(1, 8)
            .Select(i => new RawProcessSample(i, 10, $"app{i}.exe", i * 100, i * 10 * Mb))
            .ToArray();

        TopProcessesSnapshot? result = ProcessRanking.Compute(
            prev, cur, previousSampleFileTime: 50, totalPhysicalMemoryBytes: 16UL * (ulong)Gb, maxEntries: 5);

        Assert.NotNull(result);
        Assert.Equal(5, result.TopCpu.Count);
        Assert.Equal(5, result.TopMemory.Count);
        Assert.Equal("app8", result.TopCpu[0].Name);
        Assert.Equal("app8", result.TopMemory[0].Name);
    }

    [Fact]
    public void 排除系統記憶體壓縮程序_不列入排行但保留於總CPU分母()
    {
        var prev = new[]
        {
            new RawProcessSample(0, 0, "System Idle Process", 1000, 0),
            new RawProcessSample(4, 1, "Memory Compression", 500, 3600 * Mb),
            new RawProcessSample(100, 10, "chrome.exe", 200, 800 * Mb),
        };

        // 總 delta = Idle(5000) + Memory Compression(2500) + chrome(2500) = 10000
        // Memory Compression 不應出現在 TopCpu 或 TopMemory，但 chrome CPU 仍應為 2500 / 10000 = 25%
        var cur = new[]
        {
            new RawProcessSample(0, 0, "System Idle Process", 6000, 0),
            new RawProcessSample(4, 1, "Memory Compression", 3000, 3600 * Mb),
            new RawProcessSample(100, 10, "chrome.exe", 2700, 800 * Mb),
        };

        TopProcessesSnapshot? result = ProcessRanking.Compute(
            previous: prev,
            current: cur,
            previousSampleFileTime: 100,
            totalPhysicalMemoryBytes: 16UL * (ulong)Gb,
            wallElapsedTicks: 10_000,
            processorCount: 1);

        Assert.NotNull(result);
        ProcessUsage cpuTop = Assert.Single(result.TopCpu);
        Assert.Equal("chrome", cpuTop.Name);
        Assert.Equal(25.0, cpuTop.CpuPercent!.Value, precision: 2);

        ProcessUsage memTop = Assert.Single(result.TopMemory);
        Assert.Equal("chrome", memTop.Name);
        Assert.Equal(800 * Mb, memTop.MemoryBytes);
    }

    [Fact]
    public void 懸停提示內容組裝_包含排行與對應模式操作說明()
    {
        var snapshot = new MetricsSnapshot(
            Battery: default,
            CpuPercent: 24,
            RamPercent: 61,
            DiskReadBytesPerSecond: 0,
            DiskWriteBytesPerSecond: 0,
            Network: null,
            TopProcesses: new TopProcessesSnapshot(
                TopCpu: [new ProcessUsage("Code", 68.4, 900 * Mb, 5.5, 4)],
                TopMemory: [new ProcessUsage("chrome", 12.1, 2048 * Mb, 12.5, 8)]));

        ProcessTooltipModel floating = ProcessTooltipContent.Build(snapshot, taskbarMode: false);
        ProcessTooltipModel taskbar = ProcessTooltipContent.Build(snapshot, taskbarMode: true);
        ProcessTooltipModel clickThrough = ProcessTooltipContent.Build(snapshot, taskbarMode: true, clickThrough: true);

        Assert.Equal("最佔資源程序", floating.Title);
        Assert.Equal("CPU 24% · RAM 61%", floating.Summary);
        Assert.Equal("Code (4)", floating.CpuRows[0].Name);
        Assert.Equal("68.4%", floating.CpuRows[0].Value);
        Assert.Equal(Level.Warn, floating.CpuRows[0].Level);
        Assert.Equal("chrome (8)", floating.MemoryRows[0].Name);
        Assert.Equal("2.0GB (13%)", floating.MemoryRows[0].Value);
        Assert.Equal("左鍵拖曳 · 右鍵開啟選單", floating.Footer);
        Assert.Equal("右鍵開啟選單", taskbar.Footer);
        Assert.Equal("滑鼠穿透中 · 請從系統匣開啟選單", clickThrough.Footer);
    }

    [Fact]
    public void 懸停提示定位_底部工作列往上展開_頂部往下展開_右緣夾限()
    {
        var screen = new Rectangle(0, 0, 1920, 1080);
        var cardSize = new Size(300, 280);

        // 底部靠右工作列
        Point bottomRight = ProcessTooltipPlacement.Compute(
            anchorBounds: new Rectangle(1700, 1032, 200, 48),
            tooltipSize: cardSize,
            screenBounds: screen,
            dpi: 96);
        Assert.True(bottomRight.Y < 1032);
        Assert.Equal(1920 - 8 - 300, bottomRight.X);

        // 頂部工作列
        Point top = ProcessTooltipPlacement.Compute(
            anchorBounds: new Rectangle(800, 0, 200, 40),
            tooltipSize: cardSize,
            screenBounds: screen,
            dpi: 96);
        Assert.Equal(46, top.Y);
        Assert.Equal(750, top.X);
    }

    [Theory]
    [InlineData(BarVisualStyle.Obsidian, false)]
    [InlineData(BarVisualStyle.Obsidian, true)]
    [InlineData(BarVisualStyle.HudMatrix, false)]
    [InlineData(BarVisualStyle.HudMatrix, true)]
    [InlineData(BarVisualStyle.Editorial, false)]
    [InlineData(BarVisualStyle.Editorial, true)]
    public void 繪製懸停提示卡片三種風格與深淺主題_不擲出例外且確實產出畫面(BarVisualStyle style, bool light)
    {
        var snapshot = new MetricsSnapshot(
            Battery: default,
            CpuPercent: 28,
            RamPercent: 64,
            DiskReadBytesPerSecond: 0,
            DiskWriteBytesPerSecond: 0,
            Network: null,
            TopProcesses: new TopProcessesSnapshot(
                TopCpu:
                [
                    new ProcessUsage("Code", 42.5, 900 * Mb, 5.5, 4),
                    new ProcessUsage("dotnet", 86.0, 500 * Mb, 3.1, 1),
                ],
                TopMemory:
                [
                    new ProcessUsage("chrome", 4.2, 2400 * Mb, 15.0, 9),
                ]));

        ProcessTooltipModel model = ProcessTooltipContent.Build(snapshot, taskbarMode: true);
        using TooltipFontSet fonts = TooltipFontSet.Create(96);

        Size size;
        using (var probeBmp = new Bitmap(1, 1))
        using (Graphics measureG = Graphics.FromImage(probeBmp))
        {
            size = ProcessTooltipRenderer.Measure(measureG, model, fonts, style);
        }

        ThemePalette palette = BarTheme.ForFloating(light);
        using var bmp = new Bitmap(size.Width, size.Height);
        using (Graphics g = Graphics.FromImage(bmp))
        {
            ProcessTooltipRenderer.Paint(
                g,
                size,
                model,
                fonts,
                palette,
                style,
                drawOuterBorder: true,
                cornerRadius: BarRenderer.CornerRadiusFor(style, 96));
        }

        int foregroundPixels = 0;
        int footerPixels = 0;
        for (int y = 0; y < bmp.Height; y++)
        {
            for (int x = 0; x < bmp.Width; x++)
            {
                Color c = bmp.GetPixel(x, y);
                int diff = Math.Abs(c.R - palette.PanelSolid.R) + Math.Abs(c.G - palette.PanelSolid.G) + Math.Abs(c.B - palette.PanelSolid.B);
                if (diff > 60)
                {
                    foregroundPixels++;
                    if (y >= bmp.Height - 28 && y < bmp.Height - 6 && x >= 10 && x < bmp.Width - 10)
                    {
                        footerPixels++;
                    }
                }
            }
        }

        Assert.True(foregroundPixels > 300, $"{style}/{light} 提示卡片前景像素過少：{foregroundPixels}");
        Assert.True(footerPixels > 10, $"{style}/{light} 提示卡片頁尾像素過少，可能遭到裁切：{footerPixels}");
    }
}
