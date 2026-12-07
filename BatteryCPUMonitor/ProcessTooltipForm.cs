using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace BatteryCPUMonitor;

/// <summary>懸停提示卡片使用的字體組（人本無襯線標題／名稱＋等寬數值）。</summary>
internal sealed class TooltipFontSet : IDisposable
{
    public Font Title { get; }
    public Font Section { get; }
    public Font Name { get; }
    public Font Value { get; }
    public Font Summary { get; }
    public Font Footer { get; }
    public int Dpi { get; }

    private TooltipFontSet(Font title, Font section, Font name, Font value, Font summary, Font footer, int dpi)
    {
        Title = title;
        Section = section;
        Name = name;
        Value = value;
        Summary = summary;
        Footer = footer;
        Dpi = dpi;
    }

    public static TooltipFontSet Create(int dpi)
    {
        static Font Make(string family, float points, int d, FontStyle style) =>
            new(family, points * d / 72f, style, GraphicsUnit.Pixel);

        string ui = ThemeFontSet.LabelFamilyName;
        string mono = ThemeFontSet.MonoFamilyName;
        return new TooltipFontSet(
            title: Make(ui, 9.5f, dpi, FontStyle.Bold),
            section: Make(ui, 8.25f, dpi, FontStyle.Bold),
            name: Make(ui, 8.75f, dpi, FontStyle.Regular),
            value: Make(mono, 8.75f, dpi, FontStyle.Bold),
            summary: Make(mono, 8.0f, dpi, FontStyle.Regular),
            footer: Make(ui, 7.75f, dpi, FontStyle.Regular),
            dpi: dpi);
    }

    public void Dispose()
    {
        Title.Dispose();
        Section.Dispose();
        Name.Dispose();
        Value.Dispose();
        Summary.Dispose();
        Footer.Dispose();
    }
}

/// <summary>懸停提示卡片的 GDI+ 排版與繪製器，與主橫條共用三種風格與深淺主題色票。</summary>
internal static class ProcessTooltipRenderer
{
    private const string SampleCpuValue = "100.0%";
    private const string SampleMemValue = "1023MB (100%)";

    public static Size Measure(Graphics g, ProcessTooltipModel model, TooltipFontSet fonts, BarVisualStyle style)
    {
        int dpi = fonts.Dpi;
        int S(int px) => BarRenderer.Scale(px, dpi);

        int padX = S(13);
        int padY = S(10);
        int headerGap = S(14);
        int sectionGap = S(8);
        int rowTextGap = S(14);
        int rowSpacing = S(4);
        int dotSpace = S(10);
        int meterH = style == BarVisualStyle.Editorial ? 0 : S(2);
        int meterGap = style == BarVisualStyle.Editorial ? 0 : S(2);

        int titleH = BarRenderer.MeasureFloatingText(g, model.Title, fonts.Title).Height;
        int sectionH = BarRenderer.MeasureFloatingText(g, "CPU", fonts.Section).Height;
        int nameH = BarRenderer.MeasureFloatingText(g, "電A", fonts.Name).Height;
        int valueH = BarRenderer.MeasureFloatingText(g, "00", fonts.Value).Height;
        int footerH = BarRenderer.MeasureFloatingText(g, model.Footer, fonts.Footer).Height;

        int rowTextH = Math.Max(nameH, valueH);
        int rowStep = rowTextH + meterGap + meterH + rowSpacing;

        int headerW = BarRenderer.MeasureFloatingText(g, model.Title, fonts.Title).Width
            + headerGap
            + BarRenderer.MeasureFloatingText(g, model.Summary, fonts.Summary).Width;

        int cpuValueColW = BarRenderer.MeasureFloatingText(g, SampleCpuValue, fonts.Value).Width;
        int memValueColW = BarRenderer.MeasureFloatingText(g, SampleMemValue, fonts.Value).Width;
        int valueColW = Math.Max(cpuValueColW, memValueColW);

        int maxNameW = S(155);
        foreach (ProcessTooltipRow row in model.CpuRows.Concat(model.MemoryRows))
        {
            maxNameW = Math.Max(maxNameW, BarRenderer.MeasureFloatingText(g, row.Name, fonts.Name).Width);
            valueColW = Math.Max(valueColW, BarRenderer.MeasureFloatingText(g, row.Value, fonts.Value).Width);
        }

        int minContentW = Math.Max(
            Math.Max(headerW, dotSpace + maxNameW + rowTextGap + valueColW),
            BarRenderer.MeasureFloatingText(g, model.Footer, fonts.Footer).Width);
        int width = Math.Max(S(260), minContentW + padX * 2);

        int cpuBodyH = model.CpuRows.Count > 0 ? model.CpuRows.Count * rowStep - rowSpacing : rowTextH;
        int memBodyH = model.MemoryRows.Count > 0 ? model.MemoryRows.Count * rowStep - rowSpacing : rowTextH;

        int dividerBlock = sectionGap * 2 + 1;
        int height = padY
            + titleH
            + dividerBlock
            + sectionH + S(5) + cpuBodyH
            + dividerBlock
            + sectionH + S(5) + memBodyH
            + dividerBlock
            + footerH
            + padY;

        return new Size(width, height);
    }

    public static void Paint(
        Graphics g,
        Size clientSize,
        ProcessTooltipModel model,
        TooltipFontSet fonts,
        ThemePalette palette,
        BarVisualStyle style,
        bool drawOuterBorder,
        int cornerRadius)
    {
        if (clientSize.Width <= 0 || clientSize.Height <= 0)
        {
            return;
        }

        int dpi = fonts.Dpi;
        int S(int px) => BarRenderer.Scale(px, dpi);
        var fullRect = new Rectangle(0, 0, clientSize.Width, clientSize.Height);

        using (var bgBrush = new LinearGradientBrush(fullRect, palette.PanelTop, palette.PanelBottom, LinearGradientMode.Vertical))
        {
            g.FillRectangle(bgBrush, fullRect);
        }

        if (style == BarVisualStyle.HudMatrix)
        {
            BarRenderer.DrawMicroGrid(g, clientSize, palette.GridLine, S(12));
        }

        using (var specularPen = new Pen(palette.TopSpecular, 1f))
        {
            int inset = Math.Min(cornerRadius, clientSize.Width / 4);
            g.DrawLine(specularPen, inset, 1, Math.Max(inset, clientSize.Width - inset - 1), 1);
        }

        if (drawOuterBorder)
        {
            BarRenderer.DrawOuterBorder(g, clientSize, palette.Border, cornerRadius);
        }

        if (style == BarVisualStyle.HudMatrix)
        {
            BarRenderer.DrawCornerBrackets(g, clientSize, palette.Accent, dpi);
        }

        int padX = S(13);
        int padY = S(10);
        int sectionGap = S(8);
        int rowSpacing = S(4);
        int dotSize = Math.Max(4, S(5));
        int dotGap = S(5);
        int meterH = style == BarVisualStyle.Editorial ? 0 : S(2);
        int meterGap = style == BarVisualStyle.Editorial ? 0 : S(2);
        int contentRight = clientSize.Width - padX;
        int contentW = Math.Max(1, contentRight - padX);

        int y = padY;

        // 標題列
        Size titleSize = BarRenderer.MeasureFloatingText(g, model.Title, fonts.Title);
        Size summarySize = BarRenderer.MeasureFloatingText(g, model.Summary, fonts.Summary);
        BarRenderer.DrawText(g, model.Title, fonts.Title, new Point(padX, y), palette.DialogText, null);
        int summaryY = y + Math.Max(0, (titleSize.Height - summarySize.Height) / 2);
        BarRenderer.DrawText(g, model.Summary, fonts.Summary, new Point(contentRight - summarySize.Width, summaryY), palette.Label, null);
        y += titleSize.Height;

        y = DrawDivider(g, padX, contentRight, y, sectionGap, palette.Divider);

        // CPU Top 5
        y = DrawSection(
            g,
            "CPU 使用率 Top 5",
            model.CpuRows,
            "計算中…",
            padX,
            contentRight,
            contentW,
            y,
            dotSize,
            dotGap,
            meterH,
            meterGap,
            rowSpacing,
            fonts,
            palette,
            style,
            dpi);

        y = DrawDivider(g, padX, contentRight, y, sectionGap, palette.Divider);

        // 記憶體 Top 5
        y = DrawSection(
            g,
            "記憶體佔用 Top 5",
            model.MemoryRows,
            "尚無程序資料",
            padX,
            contentRight,
            contentW,
            y,
            dotSize,
            dotGap,
            meterH,
            meterGap,
            rowSpacing,
            fonts,
            palette,
            style,
            dpi);

        y = DrawDivider(g, padX, contentRight, y, sectionGap, palette.Divider);

        BarRenderer.DrawText(g, model.Footer, fonts.Footer, new Point(padX, y), palette.DialogMuted, null);
    }

    private static int DrawDivider(Graphics g, int left, int right, int y, int sectionGap, Color dividerColor)
    {
        int lineY = y + sectionGap;
        using var pen = new Pen(dividerColor, 1f);
        g.DrawLine(pen, left, lineY, right, lineY);
        return y + sectionGap * 2 + 1;
    }

    private static int DrawSection(
        Graphics g,
        string heading,
        IReadOnlyList<ProcessTooltipRow> rows,
        string emptyText,
        int left,
        int right,
        int width,
        int y,
        int dotSize,
        int dotGap,
        int meterH,
        int meterGap,
        int rowSpacing,
        TooltipFontSet fonts,
        ThemePalette palette,
        BarVisualStyle style,
        int dpi)
    {
        Size headingSize = BarRenderer.MeasureFloatingText(g, heading, fonts.Section);
        BarRenderer.DrawText(g, heading, fonts.Section, new Point(left, y), palette.Label, null);
        y += headingSize.Height + BarRenderer.Scale(5, dpi);

        int nameH = BarRenderer.MeasureFloatingText(g, "電A", fonts.Name).Height;
        int valueH = BarRenderer.MeasureFloatingText(g, "00", fonts.Value).Height;
        int rowTextH = Math.Max(nameH, valueH);

        if (rows.Count == 0)
        {
            BarRenderer.DrawText(g, emptyText, fonts.Name, new Point(left, y), palette.Neutral, null);
            return y + rowTextH;
        }

        int rowStep = rowTextH + meterGap + meterH + rowSpacing;
        for (int i = 0; i < rows.Count; i++)
        {
            ProcessTooltipRow row = rows[i];
            Color accent = palette.For(row.Level);

            if (style == BarVisualStyle.Editorial)
            {
                int tickW = Math.Max(2, BarRenderer.Scale(2, dpi));
                int tickH = Math.Max(6, BarRenderer.Scale(9, dpi));
                int tickY = y + Math.Max(0, (rowTextH - tickH) / 2);
                using var tickBrush = new SolidBrush(accent);
                g.FillRectangle(tickBrush, left, tickY, tickW, tickH);
            }
            else
            {
                SmoothingMode oldMode = g.SmoothingMode;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                try
                {
                    int dotY = y + Math.Max(0, (rowTextH - dotSize) / 2);
                    using var dotBrush = new SolidBrush(accent);
                    g.FillEllipse(dotBrush, left, dotY, dotSize, dotSize);
                }
                finally
                {
                    g.SmoothingMode = oldMode;
                }
            }

            int nameX = left + dotSize + dotGap;
            int nameY = y + (rowTextH - nameH) / 2;
            BarRenderer.DrawText(g, row.Name, fonts.Name, new Point(nameX, nameY), palette.DialogText, null);

            int valueW = BarRenderer.MeasureFloatingText(g, row.Value, fonts.Value).Width;
            int valueY = y + (rowTextH - valueH) / 2;
            BarRenderer.DrawText(g, row.Value, fonts.Value, new Point(right - valueW, valueY), accent, null);

            if (meterH > 0 && row.Ratio is double ratio)
            {
                var meterRect = new Rectangle(left, y + rowTextH + meterGap, width, meterH);
                if (style == BarVisualStyle.HudMatrix)
                {
                    BarRenderer.DrawSegmentedLedMeter(g, meterRect, ratio, accent, palette.Track, dpi);
                }
                else
                {
                    BarRenderer.DrawSmoothMicroMeter(g, meterRect, ratio, accent, palette.Track, isTaskbar: false);
                }
            }

            y += i < rows.Count - 1 ? rowStep : rowTextH + meterGap + meterH;
        }

        return y;
    }
}

/// <summary>
/// 顯示最佔資源程序 Top 5 的懸停提示卡片視窗。點擊穿透且永不搶走目前視窗的焦點。
/// </summary>
internal sealed class ProcessTooltipForm : Form
{
    private const int WS_EX_TRANSPARENT = 0x00000020;
    private const int WS_EX_TOOLWINDOW = 0x00000080;
    private const int WS_EX_NOACTIVATE = 0x08000000;
    private const uint SWP_NOSIZE = 0x0001;
    private const uint SWP_NOMOVE = 0x0002;
    private const uint SWP_NOACTIVATE = 0x0010;
    private const uint SWP_SHOWWINDOW = 0x0040;
    private static readonly IntPtr HwndTopMost = new(-1);

    private TooltipFontSet? _fonts;
    private int _fontDpi;
    private ProcessTooltipModel? _model;
    private ThemePalette _palette = BarTheme.Dark;
    private BarVisualStyle _style = BarVisualStyle.Obsidian;
    private bool _dwmRounded;

    public ProcessTooltipForm()
    {
        Text = "BatteryCPUMonitorTopProcesses";
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        TopMost = true;
        BackColor = _palette.PanelSolid;
        SetStyle(
            ControlStyles.UserPaint
            | ControlStyles.AllPaintingInWmPaint
            | ControlStyles.OptimizedDoubleBuffer
            | ControlStyles.ResizeRedraw,
            true);
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            CreateParams cp = base.CreateParams;
            cp.ExStyle |= WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_TRANSPARENT;
            return cp;
        }
    }

    public void ShowOrUpdate(
        ProcessTooltipModel model,
        Rectangle anchorBounds,
        ThemePalette palette,
        BarVisualStyle style,
        int dpi)
    {
        if (IsDisposed)
        {
            return;
        }

        dpi = Math.Max(96, dpi);
        if (_fonts is null || _fontDpi != dpi)
        {
            _fonts?.Dispose();
            _fonts = TooltipFontSet.Create(dpi);
            _fontDpi = dpi;
        }

        bool chromeChanged = _palette != palette || _style != style;
        _model = model;
        _palette = palette;
        _style = style;
        BackColor = palette.PanelSolid;

        Size cardSize;
        using (Graphics measureG = CreateGraphics())
        {
            cardSize = ProcessTooltipRenderer.Measure(measureG, model, _fonts, style);
        }

        Rectangle screenBounds = Screen.FromRectangle(anchorBounds).Bounds;
        Point location = ProcessTooltipPlacement.Compute(anchorBounds, cardSize, screenBounds, dpi);
        var targetBounds = new Rectangle(location, cardSize);

        if (Bounds != targetBounds)
        {
            Bounds = targetBounds;
        }

        if (chromeChanged || !IsHandleCreated)
        {
            UpdateChrome();
        }

        if (!Visible)
        {
            Visible = true;
        }

        SetWindowPos(Handle, HwndTopMost, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_SHOWWINDOW);
        Invalidate();
    }

    public void HideTooltip()
    {
        if (!IsDisposed && Visible)
        {
            Visible = false;
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        UpdateChrome();
    }

    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        UpdateRoundedCorners();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (_model is null || _fonts is null)
        {
            return;
        }

        ProcessTooltipRenderer.Paint(
            e.Graphics,
            ClientSize,
            _model,
            _fonts,
            _palette,
            _style,
            drawOuterBorder: !_dwmRounded,
            cornerRadius: BarRenderer.CornerRadiusFor(_style, _fontDpi));
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _fonts?.Dispose();
            _fonts = null;
        }

        base.Dispose(disposing);
    }

    private void UpdateChrome()
    {
        if (!IsHandleCreated)
        {
            return;
        }

        _dwmRounded = WindowChrome.TryApplyFloatingChrome(Handle, _style, _palette.Border);
        if (_dwmRounded)
        {
            Region? old = Region;
            Region = null;
            old?.Dispose();
        }
        else
        {
            UpdateRoundedCorners();
        }
    }

    private void UpdateRoundedCorners()
    {
        if (_dwmRounded || !IsHandleCreated || Width <= 0 || Height <= 0)
        {
            return;
        }

        int radius = BarRenderer.CornerRadiusFor(_style, Math.Max(96, _fontDpi));
        int diameter = Math.Min(Math.Min(Width, Height), 2 * radius);
        if (diameter < 2)
        {
            return;
        }

        using var path = new GraphicsPath();
        path.AddArc(0, 0, diameter, diameter, 180, 90);
        path.AddArc(Width - diameter, 0, diameter, diameter, 270, 90);
        path.AddArc(Width - diameter, Height - diameter, diameter, diameter, 0, 90);
        path.AddArc(0, Height - diameter, diameter, diameter, 90, 90);
        path.CloseFigure();

        Region? old = Region;
        Region = new Region(path);
        old?.Dispose();
    }

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint flags);
}
