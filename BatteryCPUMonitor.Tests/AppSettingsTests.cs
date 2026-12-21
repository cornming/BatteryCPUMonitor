using System.Drawing;
using BatteryCPUMonitor.Metrics;
using Xunit;

namespace BatteryCPUMonitor.Tests;

public class AppSettingsTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "BatteryCPUMonitor.Tests." + Guid.NewGuid().ToString("N"));

    private string SettingsPath => Path.Combine(_directory, "nested", "settings.json");

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    [Fact]
    public void 檔案不存在_回傳預設值()
    {
        AppSettings settings = AppSettings.Load(SettingsPath);

        Assert.Null(settings.Anchor);
        Assert.False(settings.ClickThrough);
    }

    [Fact]
    public void 存檔後再讀取_內容一致_資料夾會自動建立()
    {
        var saved = new AppSettings { Anchor = new Point(-1200, 1040), ClickThrough = true };

        Assert.True(saved.Save(SettingsPath));
        AppSettings loaded = AppSettings.Load(SettingsPath);

        Assert.Equal(new Point(-1200, 1040), loaded.Anchor);
        Assert.True(loaded.ClickThrough);
    }

    [Fact]
    public void 橫條預設是顯示的_隱藏後存檔再讀取仍是隱藏()
    {
        Assert.False(AppSettings.Load(SettingsPath).BarHidden);

        new AppSettings { BarHidden = true }.Save(SettingsPath);

        Assert.True(AppSettings.Load(SettingsPath).BarHidden);
    }

    [Fact]
    public void 舊版設定檔沒有橫條隱藏欄位_讀取後橫條照常顯示()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
        File.WriteAllText(SettingsPath, "{ \"anchorX\": 100, \"anchorY\": 200, \"clickThrough\": true }");

        Assert.False(AppSettings.Load(SettingsPath).BarHidden);
    }

    [Fact]
    public void 更新預設會先詢問_舊版設定檔升級後也一樣()
    {
        Assert.False(AppSettings.Load(SettingsPath).UpdateWithoutAsking);

        // 舊版的「自動更新」是直接安裝；沒有這個欄位的設定檔，升級後改成先詢問。
        Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
        File.WriteAllText(SettingsPath, "{ \"autoUpdate\": true }");

        AppSettings settings = AppSettings.Load(SettingsPath);
        Assert.True(settings.AutoUpdate);
        Assert.False(settings.UpdateWithoutAsking);
    }

    [Fact]
    public void 選擇不詢問直接更新_存檔後再讀取仍然記得()
    {
        new AppSettings { UpdateWithoutAsking = true }.Save(SettingsPath);

        Assert.True(AppSettings.Load(SettingsPath).UpdateWithoutAsking);
    }

    [Fact]
    public void 重設位置後_錨點清空()
    {
        var settings = new AppSettings { Anchor = new Point(10, 20) };
        settings.Anchor = null;
        settings.Save(SettingsPath);

        Assert.Null(AppSettings.Load(SettingsPath).Anchor);
    }

    [Fact]
    public void 檔案內容損毀_回傳預設值而不是當掉()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
        File.WriteAllText(SettingsPath, "{ 這不是合法的 JSON");

        AppSettings settings = AppSettings.Load(SettingsPath);

        Assert.Null(settings.Anchor);
        Assert.False(settings.ClickThrough);
    }

    [Fact]
    public void 顯示項目預設全部開啟()
    {
        Assert.Equal(VisibleItems.Default, AppSettings.Load(SettingsPath).Visible);
    }

    [Fact]
    public void 舊版設定檔沒有顯示項目欄位_讀取後維持全部開啟()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
        File.WriteAllText(SettingsPath, "{ \"anchorX\": 100, \"anchorY\": 200, \"clickThrough\": true }");

        AppSettings settings = AppSettings.Load(SettingsPath);

        Assert.Equal(new Point(100, 200), settings.Anchor);
        Assert.Equal(VisibleItems.Default, settings.Visible);
    }

    [Fact]
    public void 關掉的顯示項目_存檔後再讀取仍是關的()
    {
        new AppSettings { ShowDisk = false, ShowBattery = false, ShowGpu = false }.Save(SettingsPath);

        Assert.Equal(
            new VisibleItems(Battery: false, BatteryDetail: true, CpuRam: true, Gpu: false, Disk: false, Network: true),
            AppSettings.Load(SettingsPath).Visible);
    }

    [Fact]
    public void 嵌入哪個螢幕的工作列_預設為空值_代表主螢幕()
    {
        Assert.Null(AppSettings.Load(SettingsPath).TaskbarMonitor);
    }

    [Fact]
    public void 嵌入哪個螢幕的工作列_存檔後再讀取仍保留()
    {
        new AppSettings { TaskbarMode = true, TaskbarMonitor = @"\\.\DISPLAY2" }.Save(SettingsPath);

        AppSettings loaded = AppSettings.Load(SettingsPath);

        Assert.True(loaded.TaskbarMode);
        Assert.Equal(@"\\.\DISPLAY2", loaded.TaskbarMonitor);
    }

    [Fact]
    public void 舊版設定檔沒有螢幕欄位_讀取後維持主螢幕()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
        File.WriteAllText(SettingsPath, "{ \"taskbarMode\": true }");

        AppSettings loaded = AppSettings.Load(SettingsPath);

        Assert.True(loaded.TaskbarMode);
        Assert.Null(loaded.TaskbarMonitor);
    }

    [Fact]
    public void 感測器相關的項目預設全部關閉_舊的項目維持開啟()
    {
        VisibleItems visible = AppSettings.Load(SettingsPath).Visible;

        Assert.False(visible.Temperature);
        Assert.False(visible.Clock);
        Assert.False(visible.Power);
        Assert.False(visible.Fans);
        Assert.True(visible.Battery && visible.CpuRam && visible.Gpu && visible.Disk && visible.Network);
        Assert.False(AppSettings.Load(SettingsPath).SensorsEnabled);
    }

    [Fact]
    public void 感測器的設定存檔後再讀取仍保留()
    {
        new AppSettings { SensorsEnabled = true, ShowTemperature = true, ShowFans = true }.Save(SettingsPath);

        AppSettings loaded = AppSettings.Load(SettingsPath);

        Assert.True(loaded.SensorsEnabled);
        Assert.True(loaded.Visible.Temperature);
        Assert.True(loaded.Visible.Fans);
        Assert.False(loaded.Visible.Power);
    }

    [Fact]
    public void CPU使用率算法預設為忙碌時間()
    {
        Assert.Equal(CpuUsageMode.Time, AppSettings.Load(SettingsPath).CpuMode);
    }

    [Fact]
    public void CPU使用率算法_存檔後再讀取仍保留()
    {
        new AppSettings { CpuMode = CpuUsageMode.Utility }.Save(SettingsPath);

        Assert.Equal(CpuUsageMode.Utility, AppSettings.Load(SettingsPath).CpuMode);
        Assert.Contains("\"cpuUsageMode\": \"utility\"", File.ReadAllText(SettingsPath));
    }

    [Fact]
    public void 舊版設定檔沒有CPU使用率算法_讀取後採用忙碌時間()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
        File.WriteAllText(SettingsPath, "{ \"anchorX\": 100, \"anchorY\": 200 }");

        AppSettings loaded = AppSettings.Load(SettingsPath);

        Assert.Equal(CpuUsageMode.Time, loaded.CpuMode);
        Assert.Equal(new Point(100, 200), loaded.Anchor); // 其他設定不受影響
    }

    [Fact]
    public void CPU使用率算法的值寫壞了_只影響這一項_不會讓整個設定檔作廢()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
        File.WriteAllText(SettingsPath, "{ \"anchorX\": 100, \"anchorY\": 200, \"cpuUsageMode\": \"???\" }");

        AppSettings loaded = AppSettings.Load(SettingsPath);

        Assert.Equal(CpuUsageMode.Time, loaded.CpuMode);
        Assert.Equal(new Point(100, 200), loaded.Anchor);
    }

    [Fact]
    public void 只有一個座標_不視為有效位置()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
        File.WriteAllText(SettingsPath, "{ \"anchorX\": 100 }");

        Assert.Null(AppSettings.Load(SettingsPath).Anchor);
    }

    [Fact]
    public void 外觀風格與深淺主題預設為曜石儀表與暖曜黑()
    {
        AppSettings settings = AppSettings.Load(SettingsPath);

        Assert.Equal(BarVisualStyle.Obsidian, settings.VisualStyle);
        Assert.Equal(ThemeMode.Dark, settings.Theme);
    }

    [Fact]
    public void 外觀風格與深淺主題_存檔後再讀取仍保留()
    {
        new AppSettings { VisualStyle = BarVisualStyle.HudMatrix, Theme = ThemeMode.Light }.Save(SettingsPath);

        AppSettings loaded = AppSettings.Load(SettingsPath);
        string json = File.ReadAllText(SettingsPath);

        Assert.Equal(BarVisualStyle.HudMatrix, loaded.VisualStyle);
        Assert.Equal(ThemeMode.Light, loaded.Theme);
        Assert.Contains("\"visualStyle\": \"hud\"", json);
        Assert.Contains("\"themeMode\": \"light\"", json);
    }

    [Fact]
    public void 外觀設定的值寫壞了_只退回預設值_不影響其他設定()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
        File.WriteAllText(SettingsPath, "{ \"anchorX\": 100, \"anchorY\": 200, \"visualStyle\": \"???\", \"themeMode\": \"???\" }");

        AppSettings loaded = AppSettings.Load(SettingsPath);

        Assert.Equal(BarVisualStyle.Obsidian, loaded.VisualStyle);
        Assert.Equal(ThemeMode.Dark, loaded.Theme);
        Assert.Equal(new Point(100, 200), loaded.Anchor);
    }

    [Fact]
    public void 最佔資源程序預設開啟_關閉並存檔後再讀取仍維持關閉()
    {
        Assert.True(AppSettings.Load(SettingsPath).ShowTopProcesses);

        new AppSettings { ShowTopProcesses = false }.Save(SettingsPath);
        AppSettings loaded = AppSettings.Load(SettingsPath);

        Assert.False(loaded.ShowTopProcesses);
        Assert.False(loaded.Visible.TopProcesses);

        // 舊版設定檔缺少 showTopProcesses 欄位時預設開啟
        File.WriteAllText(SettingsPath, "{ \"anchorX\": 100, \"anchorY\": 200 }");
        Assert.True(AppSettings.Load(SettingsPath).ShowTopProcesses);
    }

    [Fact]
    public void 小螢幕自動精簡預設開啟_關閉並存檔後再讀取仍維持關閉()
    {
        Assert.True(AppSettings.Load(SettingsPath).AutoCompact);

        new AppSettings { AutoCompact = false }.Save(SettingsPath);
        Assert.False(AppSettings.Load(SettingsPath).AutoCompact);

        // 舊版設定檔缺少 autoCompact 欄位時預設開啟
        File.WriteAllText(SettingsPath, "{ \"anchorX\": 100, \"anchorY\": 200 }");
        Assert.True(AppSettings.Load(SettingsPath).AutoCompact);
    }
}
