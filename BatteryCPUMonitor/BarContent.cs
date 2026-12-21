using System.Globalization;
using BatteryCPUMonitor.Metrics;
using BatteryCPUMonitor.Sensors;

namespace BatteryCPUMonitor;

/// <summary>橫條上的一格：標籤、數值，以及數值的警示等級。</summary>
internal readonly record struct BarCell(string Label, string Value, Level Level);

/// <summary>橫條上的一欄，上下各一格。</summary>
/// <param name="ValueTemplate">
/// 用來預留數值寬度的範本字串（例如「100%」），數字位數變動時欄寬才不會跟著跳動。
/// </param>
/// <param name="TopRatio">上格若為有界指標（百分比或溫度），對應 0–1 的進度比例，供微進度條或 LED 條顯示；否則為 null。</param>
/// <param name="BottomRatio">下格若為有界指標，對應 0–1 的進度比例；否則為 null。</param>
internal readonly record struct BarColumn(
    BarCell Top,
    BarCell Bottom,
    string ValueTemplate,
    double? TopRatio = null,
    double? BottomRatio = null,
    string? LabelTemplate = null);

/// <summary>使用者選擇要顯示哪些項目。</summary>
internal readonly record struct VisibleItems(
    bool Battery,
    bool BatteryDetail,
    bool CpuRam,
    bool Gpu,
    bool Disk,
    bool Network,
    bool Temperature = false,
    bool Clock = false,
    bool Power = false,
    bool Fans = false,
    bool TopProcesses = true)
{
    public static VisibleItems All => new(true, true, true, true, true, true, true, true, true, true, true);

    /// <summary>新安裝時的預設：舊的項目全開，後來加入的感測器項目全關。</summary>
    public static VisibleItems Default => All with { Temperature = false, Clock = false, Power = false, Fans = false };

    /// <summary>
    /// 精簡顯示模式（供單螢幕或窄工作列使用）：只保留使用者已勾選的核心欄位（電量、CPU／RAM、最佔資源程序、GPU），
    /// 暫時收起次要細節欄；若四個核心欄都沒勾選，維持原本設定避免畫面變空。
    /// </summary>
    public VisibleItems Compact()
    {
        bool hasCore = Battery || CpuRam || TopProcesses || Gpu;
        return hasCore
            ? new VisibleItems(
                Battery: Battery,
                BatteryDetail: false,
                CpuRam: CpuRam,
                Gpu: Gpu,
                Disk: false,
                Network: false,
                Temperature: false,
                Clock: false,
                Power: false,
                Fans: false,
                TopProcesses: TopProcesses)
            : this;
    }
}

/// <summary>決定橫條上要顯示的內容。純計算，不碰畫面。</summary>
internal static class BarContent
{
    private const string PercentTemplate = "100%";
    private const string RateTemplate = "1023KB";
    private const string WattsTemplate = "-99.9W";
    private const string TemperatureTemplate = "100°C";
    private const string ClockTemplate = "4.2GHz";
    private const string SensorPowerTemplate = "99.9W";
    private const string FanTemplate = "9999rpm";
    private const int MaxBarProcessNameLength = 10;
    private const string ProcessLabelTemplate = "CodeEditor";
    private const int CompactBarProcessNameLength = 7;
    private const string CompactProcessLabelTemplate = "CodeApp";

    /// <summary>
    /// 依序產生各欄：電池、電池詳情、CPU／RAM、最佔資源程序、GPU、磁碟讀寫、網路上下傳。
    /// 這台電腦沒有的硬體（電池、GPU 計數器）不會有對應的欄；一欄都不剩時至少保留 CPU／RAM。
    /// </summary>
    public static IReadOnlyList<BarColumn> Build(MetricsSnapshot m, VisibleItems visible, bool compact = false)
    {
        var columns = new List<BarColumn>(4);

        if (visible.Battery && m.Battery.HasBattery)
        {
            Level level = Thresholds.ForBattery(m.Battery);
            columns.Add(new BarColumn(
                new BarCell("電量", Percent(m.Battery.Percent), level),
                PowerCell(m.Battery, m.BatteryDetail, level),
                PercentTemplate,
                TopRatio: PercentRatio(m.Battery.Percent)));
        }

        if (visible.BatteryDetail && m.Battery.HasBattery && m.BatteryDetail is BatteryDetail detail)
        {
            columns.Add(new BarColumn(
                new BarCell("功耗", Watts(detail.PowerWatts), Informational(detail.PowerWatts)),
                new BarCell("健康", Percent(detail.HealthPercent), Thresholds.ForBatteryHealth(detail.HealthPercent)),
                WattsTemplate,
                BottomRatio: PercentRatio(detail.HealthPercent)));
        }

        if (visible.CpuRam)
        {
            columns.Add(CpuRamColumn(m));
        }

        if (visible.TopProcesses
            && m.TopProcesses is TopProcessesSnapshot top
            && (top.HighestCpu is not null || top.HighestMemory is not null))
        {
            int maxNameLen = compact ? CompactBarProcessNameLength : MaxBarProcessNameLength;
            string labelTemplate = compact ? CompactProcessLabelTemplate : ProcessLabelTemplate;

            BarCell cpuCell = top.HighestCpu is ProcessUsage cpuProc
                ? new BarCell(
                    ProcessNameFormat.Truncate(cpuProc.Name, maxNameLen),
                    Percent(cpuProc.CpuPercent),
                    Thresholds.ForCpu(cpuProc.CpuPercent))
                : new BarCell("CPU", "--", Level.Neutral);

            BarCell memCell = top.HighestMemory is ProcessUsage memProc
                ? new BarCell(
                    ProcessNameFormat.Truncate(memProc.Name, maxNameLen),
                    ByteRate.Format(memProc.MemoryBytes),
                    Informational(memProc.MemoryBytes))
                : new BarCell("RAM", "--", Level.Neutral);

            columns.Add(new BarColumn(
                cpuCell,
                memCell,
                RateTemplate,
                TopRatio: PercentRatio(top.HighestCpu?.CpuPercent),
                BottomRatio: PercentRatio(top.HighestMemory?.MemoryPercent),
                LabelTemplate: labelTemplate));
        }

        if (visible.Gpu && (m.GpuPercent is not null || m.GpuMemoryBytes is not null))
        {
            columns.Add(new BarColumn(
                new BarCell("GPU", Percent(m.GpuPercent), Thresholds.ForGpu(m.GpuPercent)),
                new BarCell("顯存", ByteRate.Format(m.GpuMemoryBytes), Informational(m.GpuMemoryBytes)),
                RateTemplate,
                TopRatio: PercentRatio(m.GpuPercent)));
        }

        SensorValues? sensors = m.Sensors;

        if (visible.Temperature && sensors is { CpuTemperature: not null } or { GpuTemperature: not null })
        {
            columns.Add(new BarColumn(
                new BarCell("CPU溫", SensorFormat.Temperature(sensors!.CpuTemperature), Thresholds.ForCpuTemperature(sensors.CpuTemperature)),
                new BarCell("GPU溫", SensorFormat.Temperature(sensors.GpuTemperature), Thresholds.ForGpuTemperature(sensors.GpuTemperature)),
                TemperatureTemplate,
                TopRatio: TemperatureRatio(sensors.CpuTemperature),
                BottomRatio: TemperatureRatio(sensors.GpuTemperature)));
        }

        if (visible.Clock && (m.CpuClockMHz is not null || sensors?.GpuClockMHz is not null))
        {
            columns.Add(new BarColumn(
                new BarCell("CPU頻", SensorFormat.Clock(m.CpuClockMHz), Informational(m.CpuClockMHz)),
                new BarCell("GPU頻", SensorFormat.Clock(sensors?.GpuClockMHz), Informational(sensors?.GpuClockMHz)),
                ClockTemplate));
        }

        if (visible.Power && sensors is { CpuPowerWatts: not null } or { GpuPowerWatts: not null })
        {
            columns.Add(new BarColumn(
                new BarCell("CPU功耗", SensorFormat.Power(sensors!.CpuPowerWatts), Informational(sensors.CpuPowerWatts)),
                new BarCell("GPU功耗", SensorFormat.Power(sensors.GpuPowerWatts), Informational(sensors.GpuPowerWatts)),
                SensorPowerTemplate));
        }

        if (visible.Fans && sensors is { Fans.Count: > 0 })
        {
            FanReading first = sensors.Fans[0];
            BarCell second = sensors.Fans.Count > 1
                ? new BarCell(sensors.Fans[1].Label, SensorFormat.Fan(sensors.Fans[1].Rpm), Level.Info)
                : new BarCell(string.Empty, string.Empty, Level.Neutral);
            columns.Add(new BarColumn(new BarCell(first.Label, SensorFormat.Fan(first.Rpm), Level.Info), second, FanTemplate));
        }

        if (visible.Disk)
        {
            columns.Add(new BarColumn(
                new BarCell("讀取", ByteRate.Format(m.DiskReadBytesPerSecond), Thresholds.ForDiskRate(m.DiskReadBytesPerSecond)),
                new BarCell("寫入", ByteRate.Format(m.DiskWriteBytesPerSecond), Thresholds.ForDiskRate(m.DiskWriteBytesPerSecond)),
                RateTemplate));
        }

        if (visible.Network)
        {
            double? up = m.Network?.UploadBytesPerSecond;
            double? down = m.Network?.DownloadBytesPerSecond;
            columns.Add(new BarColumn(
                new BarCell("上傳", ByteRate.Format(up), Thresholds.ForNetworkRate(up)),
                new BarCell("下載", ByteRate.Format(down), Thresholds.ForNetworkRate(down)),
                RateTemplate));
        }

        if (columns.Count == 0)
        {
            columns.Add(CpuRamColumn(m));
        }

        return columns;
    }

    /// <summary>頻率、功耗、顯存、風扇這類純資訊讀數不是警示，有數值顯示為資訊色（鋼青藍）、沒有則是灰色。</summary>
    private static Level Informational(double? value) => value is null ? Level.Neutral : Level.Info;

    internal static double? PercentRatio(double? percent) =>
        percent is double value && double.IsFinite(value) ? Math.Clamp(value / 100.0, 0.0, 1.0) : null;

    /// <summary>溫度以 30°C–100°C 對應到 0–1 的進度條範圍。</summary>
    private static double? TemperatureRatio(double? celsius) =>
        celsius is double value && double.IsFinite(value) ? Math.Clamp((value - 30.0) / 70.0, 0.0, 1.0) : null;

    private static BarColumn CpuRamColumn(MetricsSnapshot m) => new(
        new BarCell("CPU", Percent(m.CpuPercent), Thresholds.ForCpu(m.CpuPercent)),
        new BarCell("RAM", Percent(m.RamPercent), Thresholds.ForRam(m.RamPercent)),
        PercentTemplate,
        TopRatio: PercentRatio(m.CpuPercent),
        BottomRatio: PercentRatio(m.RamPercent));

    /// <summary>系統匣圖示的提示文字，例如「電量 82% · CPU 12% · RAM 61% · ↑1.1KB ↓8.6KB」。</summary>
    public static string TrayText(MetricsSnapshot m)
    {
        var parts = new List<string>(4);

        if (m.Battery.HasBattery)
        {
            parts.Add($"電量 {Percent(m.Battery.Percent)}");
        }

        parts.Add($"CPU {Percent(m.CpuPercent)}");
        parts.Add($"RAM {Percent(m.RamPercent)}");

        if (m.Network is NetworkRate rate)
        {
            parts.Add($"↑{ByteRate.Format(rate.UploadBytesPerSecond)} ↓{ByteRate.Format(rate.DownloadBytesPerSecond)}");
        }

        return string.Join(" · ", parts);
    }

    /// <summary>電池欄的下格：估計的充滿時間、充電中、已接電源，或估計的剩餘時間。</summary>
    private static BarCell PowerCell(BatterySnapshot battery, BatteryDetail? detail, Level level)
    {
        if (battery.IsCharging)
        {
            return detail?.SecondsToFull is int toFull
                ? new BarCell("充滿", Duration(toFull), level)
                : new BarCell("電源", "充電中", level);
        }

        if (battery.IsPluggedIn)
        {
            return new BarCell("電源", "已接上", level);
        }

        return battery.SecondsRemaining is int seconds
            ? new BarCell("剩餘", Duration(seconds), level)
            : new BarCell("電源", "電池", level);
    }

    internal static string Percent(double? value) =>
        value is null
            ? "--"
            : ((int)Math.Round(value.Value, MidpointRounding.AwayFromZero)).ToString(CultureInfo.InvariantCulture) + "%";

    /// <summary>瓦數附正負號：充電為「+45.0W」、放電為「-12.3W」；沒有數值時為「--」。</summary>
    internal static string Watts(double? watts)
    {
        if (watts is not double value || !double.IsFinite(value))
        {
            return "--";
        }

        double magnitude = Math.Abs(value);
        string number = magnitude >= 99.95
            ? Math.Round(magnitude, MidpointRounding.AwayFromZero).ToString("0", CultureInfo.InvariantCulture)
            : magnitude.ToString("0.0", CultureInfo.InvariantCulture);
        string sign = number is "0.0" ? "" : value > 0 ? "+" : "-";
        return sign + number + "W";
    }

    /// <summary>秒數轉成「時:分」，例如 5400 秒為「1:30」。</summary>
    internal static string Duration(int seconds)
    {
        int minutes = Math.Max(0, seconds) / 60;
        return string.Create(CultureInfo.InvariantCulture, $"{minutes / 60}:{minutes % 60:00}");
    }
}

/// <summary>把位元組數（每秒的傳輸量，或記憶體用量）轉成好讀的字串。為了節省空間，速率不附「/s」。</summary>
internal static class ByteRate
{
    /// <summary>例如 46285 → 「45.2KB」、4089446 → 「3.9MB」；沒有數值時為「--」。</summary>
    public static string Format(double? bytesPerSecond)
    {
        if (bytesPerSecond is not double value || !double.IsFinite(value) || value < 0)
        {
            return "--";
        }

        double kb = value / 1024;
        if (kb < 1023.5)
        {
            return Number(kb) + "KB";
        }

        double mb = kb / 1024;
        return mb < 1023.5 ? Number(mb) + "MB" : Number(mb / 1024) + "GB";
    }

    // 未滿 100 顯示一位小數，100 以上顯示整數，字串最長六個字元。
    private static string Number(double value) =>
        value >= 99.95
            ? Math.Round(value, MidpointRounding.AwayFromZero).ToString("0", CultureInfo.InvariantCulture)
            : value.ToString("0.0", CultureInfo.InvariantCulture);
}
