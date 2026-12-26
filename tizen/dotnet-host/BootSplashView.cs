using System;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;

namespace PcsxTizenTv;

/// <summary>Boot PCSX TV — fundo noturno, marca ciano, barra segmentada.</summary>
internal sealed class BootSplashView
{
    private readonly View _root;
    private readonly View _chrome;
    private readonly TextLabel _mark;
    private readonly TextLabel _brand;
    private readonly TextLabel _tagline;
    private readonly TextLabel _phase;
    private readonly TextLabel _detail;
    private readonly TextLabel _wait;
    private readonly TextLabel _symbols;
    private readonly PsxSegmentProgress _progress;
    private readonly ImageView _shellBg;
    private string _shellBgPath = "";
    private float _progress01 = 0.12f;

    internal BootSplashView()
    {
        _root = new View
        {
            BackgroundColor = Color.Transparent,
            WidthResizePolicy = ResizePolicyType.FillToParent,
            HeightResizePolicy = ResizePolicyType.FillToParent,
        };
        _chrome = new View
        {
            BackgroundColor = UiTheme.OplBar,
            BorderlineWidth = 3,
            BorderlineColor = UiTheme.FocusBorder,
        };

        _mark = new TextLabel
        {
            Text = UiStrings.BootMark,
            PointSize = 52f,
            TextColor = UiTheme.Cyan,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        _brand = new TextLabel
        {
            Text = UiStrings.BootBrand,
            PointSize = 22f,
            TextColor = UiTheme.TextPrimary,
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        _tagline = new TextLabel
        {
            Text = UiStrings.BootFirstRun,
            PointSize = 18f,
            TextColor = UiTheme.TextMuted,
            HorizontalAlignment = HorizontalAlignment.Center,
            MultiLine = true,
            Ellipsis = true,
        };
        _phase = new TextLabel
        {
            Text = UiStrings.BootPreparing,
            PointSize = 28f,
            TextColor = UiTheme.OplSelected,
            HorizontalAlignment = HorizontalAlignment.Center,
            MultiLine = true,
            Ellipsis = true,
        };
        _detail = new TextLabel
        {
            Text = "",
            PointSize = 20f,
            TextColor = UiTheme.TextMuted,
            HorizontalAlignment = HorizontalAlignment.Center,
            MultiLine = true,
            Ellipsis = true,
        };
        _wait = new TextLabel
        {
            Text = UiStrings.BootWait,
            PointSize = 17f,
            TextColor = UiTheme.TextDim,
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        _symbols = new TextLabel
        {
            Text = UiStrings.PadSymbols,
            PointSize = 20f,
            TextColor = UiTheme.TextDim,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        _progress = new PsxSegmentProgress(_root);
        _shellBg = ShellBackdrop.CreateLayer();
        _root.Add(_shellBg);

        _root.Add(_chrome);
        _root.Add(_mark);
        _root.Add(_brand);
        _root.Add(_tagline);
        _root.Add(_phase);
        _root.Add(_detail);
        _root.Add(_wait);
        _root.Add(_symbols);
    }

    internal View Root => _root;

    internal void Show()
    {
        _root.Show();
        _root.Raise();
        Layout(Window.Instance.WindowSize);
        ShellBackdrop.Ensure(_shellBg, ref _shellBgPath, () => _shellBg.Lower());
    }

    internal void Hide() => _root.Hide();

    internal void SetPhase(string phase, string? detail = null)
    {
        _phase.Text = string.IsNullOrWhiteSpace(phase) ? UiStrings.BootPreparing : phase;
        if (detail != null)
            _detail.Text = detail;
        ApplyProgressBarOnly();
    }

    internal void SetProgress(float value01)
    {
        _progress01 = Math.Clamp(value01, 0.05f, 1f);
        ApplyProgressBarOnly();
    }

    internal void Layout(Size2D size)
    {
        _root.Size = size;
        var w = (int)size.Width;
        var h = (int)size.Height;

        ShellBackdrop.LayoutFull(_shellBg, w, h);
        ShellBackdrop.Ensure(_shellBg, ref _shellBgPath, () => _shellBg.Lower());

        _chrome.PositionX = 0;
        _chrome.PositionY = 0;
        _chrome.WidthSpecification = w;
        _chrome.HeightSpecification = 72;

        const int blockH = 320;
        var top = h / 2 - blockH / 2;

        _mark.PositionX = 0;
        _mark.PositionY = top;
        _mark.WidthSpecification = w;
        _mark.HeightSpecification = 80;

        _brand.PositionX = 0;
        _brand.PositionY = top + 72;
        _brand.WidthSpecification = w;
        _brand.HeightSpecification = 36;

        _tagline.PositionX = 64;
        _tagline.PositionY = top + 108;
        _tagline.WidthSpecification = Math.Max(200, w - 128);
        _tagline.HeightSpecification = 48;

        _phase.PositionX = 48;
        _phase.PositionY = top + 158;
        _phase.WidthSpecification = Math.Max(200, w - 96);
        _phase.HeightSpecification = 72;

        _detail.PositionX = 48;
        _detail.PositionY = top + 228;
        _detail.WidthSpecification = Math.Max(200, w - 96);
        _detail.HeightSpecification = 56;

        var barW = Math.Max(360, (int)(w * 0.44f));
        var barX = (w - barW) / 2;
        var barY = top + 288;
        _progress.Layout(barX, barY, barW, 16);
        _progress.SetDeterminate(_progress01);

        _wait.PositionX = 0;
        _wait.PositionY = barY + 28;
        _wait.WidthSpecification = w;
        _wait.HeightSpecification = 32;

        _symbols.PositionX = 0;
        _symbols.PositionY = (int)(h - 56);
        _symbols.WidthSpecification = w;
        _symbols.HeightSpecification = 40;
    }

    private void ApplyProgressBarOnly() =>
        _progress.SetDeterminate(_progress01);
}