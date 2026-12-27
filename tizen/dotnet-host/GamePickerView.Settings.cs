using System;
using System.Collections.Generic;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;

namespace PcsxTizenTv;

internal sealed partial class GamePickerView
{
    private readonly List<TextLabel> _values = new();
    private readonly View _sample = new() { BackgroundColor = Color.Black };
    private readonly ImageView _chart = new() { FittingMode = FittingModeType.Fill };
    private VideoPresentSettings? _lastSample;
    private byte[]? _pattern;

    private static readonly AppLanguage[] Languages = (AppLanguage[])Enum.GetValues(typeof(AppLanguage));
    private bool _choosingLanguage;
    private bool ChoosingOption => _selector.HasValue || _choosingLanguage;

    internal void ConfirmLanguage()
    {
        _notice = "";
        if (!_choosingLanguage)
        {
            _choice = Array.IndexOf(Languages, UiLocale.Current);
            _choices = Array.ConvertAll(Languages, UiLocale.NameOf);
            _choosingLanguage = true;
            return;
        }

        _choosingLanguage = false;
        UiLocale.Set(Languages[_choice]);
    }

    private void PaintLanguages()
    {
        _pageBody.Hide();
        _title.Text = UiStrings.TabMenu + "   /   " + UiStrings.MenuLanguage;
        for (int i = 0; i < Languages.Length; i++)
        {
            var label = _choices[i];
            if (Languages[i] == UiLocale.Current)
                label += " — " + Pick("Atual", "Current", "Actual");
            PaintSetting(i, label, i == _choice);
            SetCardInset(i);
        }
        _footer.Text = Pick("↑ ↓ Escolher     OK Aplicar     Voltar Cancelar",
            "↑ ↓ Choose     OK Apply     Back Cancel", "↑ ↓ Elegir     OK Aplicar     Volver Cancelar");
    }

    private VideoOptionId? _selector;
    private int _choice;
    private int[] _codes = Array.Empty<int>();
    private string[] _choices = Array.Empty<string>();
    internal bool AppliedChoice { get; private set; }

    private bool OpenSelector(VideoOptionId id)
    {
        int selected;
        var inherit = _gameVideoEditor ? "Global · " + VideoOptionCatalog.Get(id).Value()
            : Pick("Usar perfil", "Use preset", "Usar perfil");
        switch (id)
        {
            case VideoOptionId.Resolution:
                selected = VideoCoreSettingsStore.RequestedResolution;
                _codes = _gameVideoEditor ? new[] { -1, 0, 1 } : new[] { 0, 1, 2 };
                if (!_gameVideoEditor) inherit += RenderProfileDefs.Enhanced(RenderProfileStore.Current) ? " (2×)" : " (1×)";
                _choices = new[] { inherit, Pick("1× nativa","1× native","1× nativa"), Pick("2× aprimorada","2× enhanced","2× mejorada") };
                break;
            case VideoOptionId.Sampling:
                selected = (int)VideoUpscaleStore.Sampling;
                _codes = new[] { _gameVideoEditor ? -1 : 0, 1, 3, 4 };
                _choices = new[] { inherit, "Pixels (Nearest)", "Bilinear", Pick("Bilinear nítido","Sharp bilinear","Bilineal nítido") };
                break;
            case VideoOptionId.Aspect:
                selected = (int)AspectModeStore.Current;
                _codes = _gameVideoEditor ? new[] { -1, 0, 2, 1, 3 } : new[] { 0, 2, 1, 3 };
                var modes = new List<string> { "4:3", Pick("4:3 inteiro","4:3 integer","4:3 entero"),
                    Pick("16:9 esticado","16:9 stretch","16:9 estirado"), "16:9 zoom" };
                if (_gameVideoEditor) modes.Insert(0, inherit);
                _choices = modes.ToArray();
                break;
            case VideoOptionId.Profile:
                selected = (int)RenderProfileStore.Current;
                _codes = new[] { 4, 0, 1, 2, 5, 3, 6, 7 };
                _choices = Array.ConvertAll(_codes, code => RenderProfileDefs.Label((RenderProfile)code));
                break;
            case VideoOptionId.PadOne:
            case VideoOptionId.PadTwo:
                selected = -1;
                _codes = new[] { -1, 0, 1, 2 };
                _choices = new[] { inherit, ControllerModes.Label(0), ControllerModes.Label(1), ControllerModes.Label(2) };
                break;
            case VideoOptionId.Zoom:
                selected = VideoGeometryStore.Current.Zoom;
                var levels = new List<int>();
                if (_gameVideoEditor) levels.Add(-1);
                for (int n = 80; n <= 200; n += 5) levels.Add(n);
                _codes = levels.ToArray();
                _choices = Array.ConvertAll(_codes, n => n == -1 ? inherit : n + "%");
                break;
            default:
                _codes = PictureStore.Choices(id);
                if (_codes.Length == 0) return false;
                selected = PictureStore.Get(id);
                _choices = Array.ConvertAll(_codes, n => PictureStore.Format(id, n));
                break;
        }
        if (_gameVideoEditor) selected = GameVideoProfileStore.EditorChoice(id);
        _choice = Math.Max(0, Array.IndexOf(_codes, selected));
        _selector = id;
        PaintChrome();
        return true;
    }

    private void ApplyChoice(VideoOptionId id)
    {
        var code = _codes[_choice];
        if (_gameVideoEditor) GameVideoProfileStore.SelectEditor(id, code);
        else
        {
            switch (id)
            {
                case VideoOptionId.Zoom: VideoGeometryStore.SelectZoom(code); break;
                default: PictureStore.Set(id, code); break;
                case VideoOptionId.Resolution: VideoCoreSettingsStore.SelectResolution(code); break;
                case VideoOptionId.Sampling: VideoUpscaleStore.Select((TvUpscaleSampling)code); break;
                case VideoOptionId.Aspect: AspectModeStore.Set((AspectMode)code); break;
                case VideoOptionId.Profile: RenderProfileStore.ResetTo((RenderProfile)code, preserveGeometry: true); break;
            }
            AppliedChoice = true;
        }
        _selector = null;
        _confirmVideoUntil = 0;
    }

    private void BuildSettings()
    {
        foreach (var card in _optionCards)
        {
            var value = Label();
            value.TextColor = UiTheme.Cyan;
            value.HorizontalAlignment = HorizontalAlignment.End;
            card.Add(value);
            _values.Add(value);
        }
        _chart.PivotPoint = PivotPoint.TopLeft;
        _chart.ParentOrigin = ParentOrigin.TopLeft;
        _chart.PositionUsesPivotPoint = true;
        _chart.WidthResizePolicy = _chart.HeightResizePolicy = ResizePolicyType.Fixed;
        _sample.Add(_chart);
        _root.Add(_sample);
        _sample.Hide();
    }

    private void PaintSetting(int i, string label, bool focused)
    {
        focused &= !BackFocused;
        var card = _optionCards[i];
        var split = label.IndexOf(" — ", StringComparison.Ordinal);
        card.Text = split < 0 ? label : label[..split];
        _values[i].Text = split < 0 ? "" : label[(split + 3)..];
        card.BackgroundColor = focused ? UiTheme.RowSelected : UiTheme.Panel;
        card.TextColor = focused ? UiTheme.Ice : UiTheme.TextMuted;
        card.BorderlineWidth = focused ? 4 * _unit : 0;
        card.BorderlineColor = UiTheme.FocusBorder;
        card.Show();
        card.Raise();
    }

    private void LayoutSettings()
    {
        int Px(int value) => (int)Math.Round(value * _unit);
        void Box(View v, int x, int y, int width, int height, int font = 0)
        {
            v.Position = new Position(Px(x), Px(y));
            v.WidthSpecification = Px(width);
            v.HeightSpecification = Px(height);
            if (v is TextLabel text) text.PixelSize = font * _unit;
        }
        Box(_title, 84, 34, 1730, 92, 42);
        _title.Padding = new Extents(10, 10, 0, 0);
        _title.BackgroundColor = Color.Transparent;
        _subtitle.Hide();
        Box(_pageBody, 448, 188, 1340, 710, 29);
        for (var i = 0; i < _tabs.Count; i++)
        {
            Box(_tabs[i], 96, 182 + i * 94, 292, 82, 26);
            _tabs[i].CornerRadius = Px(15);
        }
        for (var i = 0; i < _optionCards.Count; i++)
        {
            var card = _optionCards[i];
            Box(card, 420, 182 + i * 99, 829, 86, 28);
            card.CornerRadius = Px(15);
            Box(_values[i], 463, 0, 345, 86, 25);
            SetCardInset(i);
        }
        var video = _page == PageVideo;
        Box(_optionHint, 1280, video ? 516 : 182, 544, video ? 384 : 718, 25);
        _optionHint.CornerRadius = Px(16);
        Box(_sample, 1280, 182, 544, 306);
        Box(_controllerStatus, 92, 913, 1730, 42, 23);
        Box(_footer, 90, 965, 1740, 72, 26);
        _footer.BackgroundColor = Color.Transparent;
        if (video) PaintSample();
    }

    private void SetCardInset(int i)
    {
        var right = string.IsNullOrEmpty(_values[i].Text) ? 18 : 375;
        _optionCards[i].Padding = new Extents((ushort)(24 * _unit), (ushort)(right * _unit), 0, 0);
    }

    private void PaintSample()
    {
        if (!_visible || _page != PageVideo) return;
        var settings = RenderProfileStore.PresentSettings;
        if (_gameVideoEditor) GameVideoProfileStore.ApplyEditor(settings);
        int w = 320, h = 240;
        if (settings.Effects.Scale != 0) { w *= 2; h *= 2; }
        var crop = VideoViewport.SourceCrop(w, h, 4.0 / 3, 1920, 1080, settings.Aspect, settings.Geometry);
        var frame = VideoViewport.Output(1920, 1080, w, h, 4.0 / 3, crop, settings);
        float scale = _unit * 544 / 1920;
        _chart.Position = new Position((int)(frame.X * scale), (int)(frame.Y * scale));
        _chart.WidthSpecification = (int)(frame.Width * scale);
        _chart.HeightSpecification = (int)(frame.Height * scale);
        _sample.Show();
        if (_lastSample != null && settings.Matches(_lastSample)) return;
        w = 320; h = 240;
        var path = LibraryAssets.ChartPath();
        if (path == null) { _sample.Hide(); return; }
        if (_pattern == null)
        {
            _pattern = CoverArtPixmap.DecodeRgba(path, out var width, out var height);
            if (width != w || height != h) _pattern = null;
        }
        if (_pattern == null) { _sample.Hide(); return; }
        var filtered = new PicturePipeline().Process(_pattern, ref w, ref h, settings);
        crop = VideoViewport.SourceCrop(w, h, 4.0 / 3, 1920, 1080, settings.Aspect, settings.Geometry);
        var pixels = new byte[crop.Width * crop.Height * 4];
        VideoViewport.CopyCrop(filtered, w, crop, pixels);
        CoverArtUi.Clear(_chart);
        if (!CoverArtPixmap.Bind(_chart, path, pixels, crop.Width, crop.Height)) { _sample.Hide(); return; }
        _chart.FittingMode = FittingModeType.Fill;
        CoverArtPixmap.PresentIfBound(_chart, null);
        try { NuiVideoPresenter.SetSampling(_chart, _chart.ResourceUrl, settings, crop.Width, crop.Height); }
        catch (Exception ex) { HostDiag.FailOnce("chart-sampling", ex); }
        _lastSample = settings;
    }
}
