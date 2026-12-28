using System;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;

namespace PcsxTizenTv;

/// <summary>Loading ao abrir jogo — Please wait + título + blocos PS1.</summary>
internal sealed class LoadingOverlayView
{
    private readonly View _root;
    private readonly View _chrome;
    private readonly TextLabel _wait;
    private readonly TextLabel _title;
    private readonly TextLabel _detail;
    private readonly TextLabel _status;
    private readonly TextLabel _symbols;
    private readonly PsxSegmentProgress _progress;
    private readonly ImageView _shellBg;
    private string _shellBgPath = "";
    private int _animStep;
    private float _progress01 = -1f;

    internal LoadingOverlayView()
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
        _wait = new TextLabel
        {
            Text = UiStrings.LoadingPleaseWait,
            PointSize = 22f,
            TextColor = UiTheme.TextMuted,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        _title = new TextLabel
        {
            Text = UiStrings.LoadingDisc,
            PointSize = 36f,
            TextColor = UiTheme.OplSelected,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        _detail = new TextLabel
        {
            PointSize = 28f,
            TextColor = UiTheme.TextPrimary,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            MultiLine = true,
            Ellipsis = true,
        };
        _status = new TextLabel
        {
            PointSize = 19f,
            TextColor = UiTheme.TextMuted,
            HorizontalAlignment = HorizontalAlignment.Center,
            MultiLine = true,
            Ellipsis = true,
        };
        _symbols = new TextLabel
        {
            Text = UiStrings.PadSymbols,
            PointSize = 20f,
            TextColor = UiTheme.TextPrimary,
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        _progress = new PsxSegmentProgress(_root);
        _shellBg = ShellBackdrop.CreateLayer();
        _root.Add(_shellBg);

        _root.Add(_chrome);
        _root.Add(_wait);
        _root.Add(_title);
        _root.Add(_detail);
        _root.Add(_status);
        _root.Add(_symbols);
    }

    internal View Root => _root;

    internal void Show(string? gameName)
    {
        SetTransferMode(false);
        _progress01 = -1f;
        _animStep = 0;
        _detail.Text = string.IsNullOrEmpty(gameName) ? UiStrings.LoadingSelected : TruncateTitle(gameName);
        _status.Text = UiStrings.LoadingPrep;
        _title.Text = UiStrings.LoadingDisc;
        _root.Show();
        _root.Raise();
        Layout(Window.Instance.WindowSize);
        ShellBackdrop.Ensure(_shellBg, ref _shellBgPath, () => _shellBg.Lower());
    }

    internal void SetTransferMode(bool downloading) =>
        _symbols.Text = downloading ? UiStrings.CancelKey : UiStrings.PauseShortcut;

    internal void SetStatus(string? line) =>
        _status.Text = string.IsNullOrWhiteSpace(line) ? UiStrings.LoadingPrep : line;

    internal void SetDetail(string? line)
    {
        if (string.IsNullOrWhiteSpace(line))
            _detail.Text = UiStrings.LoadingSelected;
        else
            _detail.Text = line.Length > 220 ? line[..217] + "…" : line;
    }

    internal void SetProgress(float value01)
    {
        _progress01 = Math.Clamp(value01, 0f, 1f);
        _progress.SetDeterminate(_progress01);
    }

    internal void Tick()
    {
        _animStep++;
        if (_progress01 >= 0f)
            _progress.SetDeterminate(_progress01);
        else
            _progress.SetIndeterminate(_animStep / 3);
    }

    internal void Hide() => _root.Hide();

    internal void Layout(Size2D size)
    {
        _root.Size = size;
        var w = (int)size.Width;
        var h = (int)size.Height;
        var mid = h / 2;

        ShellBackdrop.LayoutFull(_shellBg, w, h);
        ShellBackdrop.Ensure(_shellBg, ref _shellBgPath, () => _shellBg.Lower());

        _chrome.PositionX = 0;
        _chrome.PositionY = 0;
        _chrome.WidthSpecification = w;
        _chrome.HeightSpecification = 64;

        _wait.PositionX = 0;
        _wait.PositionY = mid - 120;
        _wait.WidthSpecification = w;
        _wait.HeightSpecification = 36;

        _title.PositionX = 0;
        _title.PositionY = mid - 76;
        _title.WidthSpecification = w;
        _title.HeightSpecification = 52;

        _detail.PositionX = 56;
        _detail.PositionY = mid - 16;
        _detail.WidthSpecification = Math.Max(200, w - 112);
        _detail.HeightSpecification = 72;

        _status.PositionX = 56;
        _status.PositionY = mid + 56;
        _status.WidthSpecification = Math.Max(200, w - 112);
        _status.HeightSpecification = 64;

        var barW = Math.Max(320, (int)(w * 0.42f));
        var barX = (w - barW) / 2;
        var barY = mid + 132;
        _progress.Layout(barX, barY, barW, 16);
        if (_progress01 >= 0f)
            _progress.SetDeterminate(_progress01);
        else
            _progress.SetIndeterminate(_animStep / 3);

        _symbols.PositionX = 0;
        _symbols.PositionY = (int)(h - 52);
        _symbols.WidthSpecification = w;
        _symbols.HeightSpecification = 40;
    }

    private static string TruncateTitle(string name)
    {
        if (name.Length <= 48)
            return name;
        return name[..45] + "…";
    }
}