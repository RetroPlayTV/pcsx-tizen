using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;

namespace PcsxTizenTv;

/// <summary>Biblioteca estilo OPL: JOGOS | REDE | VIDEO | MENU.</summary>
internal sealed partial class GamePickerView
{
    private const int VisibleRows = 11;
    private const int RowH = 58;
    private const int Thumb = 56;
    private const int OplThumb = 48;
    private const int RowGap = 4;
    private const float HeaderH = 92f;
    private const float FooterH = 56f;
    private static int DiscD => CoverArtRaster.DiscD;

    private static void PreviewPanelSize(out int pw, out int ph)
    {
        if (LibraryUiStore.CoverLayout == CoverArtLayout.JewelCase)
        {
            pw = CoverArtRaster.JewelW;
            ph = CoverArtRaster.PreviewH;
        }
        else if (LibraryUiStore.CoverLayout == CoverArtLayout.Front)
        {
            pw = CoverArtRaster.PreviewW; ph = CoverArtRaster.PreviewH;
        }
        else
        {
            pw = DiscD;
            ph = DiscD;
        }
    }

    private readonly View _root;
    private readonly View _previewPanel;
    private readonly View _previewFrame;
    private readonly ImageView _previewArt;
    private readonly TextLabel _previewInitial;
    private readonly TextLabel _previewLoad;
    private readonly CoverPreviewSpinner _previewSpinner;
    private bool _previewLoading;
    private string? _previewShownPath;
    private long _previewDeadline, _prefetchAt, _coverBindRetryAt;
    private int _localRasterBusy;
    private string _coverStatus = "";
    private bool _visible;
    private readonly List<TextLabel> _optionCards = new();
    private readonly List<TextLabel> _tabs = new();
    private readonly TextLabel _optionHint;
    private string _lastPreviewKey = "";
    private string _libraryBgBoundPath = "";
    private bool _backdropStacked;
    private readonly View _previewMat;
    private readonly ImageView _heroBackdrop;
    private readonly View _heroDim;
    private readonly View _listScrim;
    private readonly TextLabel _title;
    private readonly TextLabel _subtitle;
    private readonly TextLabel _empty;
    private readonly View _list;
    private readonly TextLabel _heroTitle;
    private readonly TextLabel _heroHint;
    private readonly TextLabel _heroFacts;
    private readonly TextLabel _heroBlurb;
    private readonly ImageView[] _heroShots = new ImageView[3];
    private readonly TextLabel _footer;
    private readonly TextLabel _controllerStatus;
    private readonly TextLabel _pageBody;
    private readonly List<ListRow> _rows = new();
    private IReadOnlyList<GameEntry> _games = Array.Empty<GameEntry>();
    private int _selected;
    private const int PageGames = 0;
    private const int PageNet = 1;
    private const int PageVideo = 2;
    private const int PageCovers = 3;
    private const int PageStorage = 4;
    private const int PageMenu = 5;
    private const int PageCount = 6;
    private int _page;
    private bool _aboutOpen;
    private VideoCategory? _videoCategory;
    private bool _gameVideoEditor;
    private bool _fromShelfEditor;
    private long _confirmVideoUntil;
    private const int VideoPageSize = 7;
    private int _optionRow;
    internal bool BackFocused { get; private set; }
    private bool _editing;
    private int _editPart;
    private readonly int[] _oct = new int[4];
    private int _editPort = 9090;
    private string _notice = "";
    private string _profileLabel = "";
    private string _romLabel = "";
    private Size2D _lastSize = new(1920, 1080);

    internal bool IsAnimating => false;

    private sealed class ListRow
    {
        internal View Shell = null!;
        internal View FocusGlow = null!;
        internal View Row = null!;
        internal View ArtBg = null!;
        internal ImageView Art = null!;
        internal TextLabel Initial = null!;
        internal TextLabel Title = null!;
        internal string ArtKey = "";
    }

    internal GamePickerView(string directory)
    {
        _collection = new TvCollection(directory);
        _root = new View
        {
            BackgroundColor = Color.Transparent,
            WidthResizePolicy = ResizePolicyType.FillToParent,
            HeightResizePolicy = ResizePolicyType.FillToParent,
        };

        _title = new TextLabel
        {
            Text = UiStrings.LibraryTitle,
            PointSize = 38f,
            TextColor = UiTheme.TextPrimary,
            BackgroundColor = UiTheme.Header,
            BorderlineWidth = 0,
            HorizontalAlignment = HorizontalAlignment.Begin,
            VerticalAlignment = VerticalAlignment.Center,
            Padding = new Extents(56, 24, 12, 8),
        };
        _subtitle = new TextLabel
        {
            Text = "0 jogos",
            PointSize = 18f,
            TextColor = UiTheme.TextMuted,
            BackgroundColor = UiTheme.Header,
            HorizontalAlignment = HorizontalAlignment.Begin,
            VerticalAlignment = VerticalAlignment.Center,
            Padding = new Extents(56, 24, 0, 12),
        };
        _empty = new TextLabel
        {
            Text = UiStrings.NoRoms,
            PointSize = 22f,
            TextColor = UiTheme.TextDim,
            HorizontalAlignment = HorizontalAlignment.Center,
            MultiLine = true,
            Ellipsis = true,
        };

        _heroBackdrop = new ImageView
        {
            FittingMode = FittingModeType.ScaleToFill,
            Opacity = 1f,
            SynchronousLoading = false,
            WidthResizePolicy = ResizePolicyType.Fixed,
            HeightResizePolicy = ResizePolicyType.Fixed,
        };
        _heroBackdrop.AnchorPoint = AnchorPoint.TopLeft;
        _heroBackdrop.ParentOrigin = ParentOrigin.TopLeft;
        _heroDim = new View { BackgroundColor = UiTheme.OplDim };
        _heroDim.AnchorPoint = AnchorPoint.TopLeft;
        _heroDim.ParentOrigin = ParentOrigin.TopLeft;
        _listScrim = new View { BackgroundColor = UiTheme.OplListScrim, Opacity = 1f };

        _previewPanel = new View { BackgroundColor = Color.Transparent };
        _previewFrame = new View
        {
            BackgroundColor = Color.Transparent,
            BorderlineWidth = 0f,
        };
        _previewMat = new View { BackgroundColor = UiTheme.NightPanel, Opacity = 0.92f };
        _previewArt = new ImageView
        {
            FittingMode = FittingModeType.ShrinkToFit,
            SynchronousLoading = true,
            BackgroundColor = Color.Transparent,
            WidthResizePolicy = ResizePolicyType.Fixed,
            HeightResizePolicy = ResizePolicyType.Fixed,
        };
        _previewInitial = new TextLabel
        {
            PointSize = 72f,
            TextColor = UiTheme.TextMuted,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        _previewLoad = new TextLabel
        {
            Text = UiStrings.CoverLoading,
            PointSize = 20f,
            TextColor = UiTheme.OplSelected,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            MultiLine = true,
        };
        _previewLoad.Hide();
        _previewSpinner = new CoverPreviewSpinner(_previewFrame);
        _previewFrame.Add(_previewMat);
        _previewFrame.Add(_previewInitial);
        _previewFrame.Add(_previewLoad);
        _previewFrame.Add(_previewArt);
        _previewPanel.Add(_previewFrame);

        _list = new View { BackgroundColor = Color.Transparent };
        _heroTitle = new TextLabel
        {
            Text = UiStrings.PickGame,
            PointSize = 40f,
            TextColor = UiTheme.OplSelected,
            HorizontalAlignment = HorizontalAlignment.Begin,
            Ellipsis = true,
            MultiLine = true,
            Padding = new Extents(4, 4, 8, 4),
        };
        _heroHint = new TextLabel
        {
            Text = "Capa do jogo seleccionado",
            PointSize = 16f,
            TextColor = UiTheme.TextMuted,
            HorizontalAlignment = HorizontalAlignment.Begin,
            MultiLine = true,
            Ellipsis = true,
        };
        _heroFacts = new TextLabel
        {
            PointSize = 19f,
            TextColor = UiTheme.OplList,
            HorizontalAlignment = HorizontalAlignment.Begin,
            MultiLine = true,
            Ellipsis = true,
            Padding = new Extents(4, 4, 2, 2),
        };
        _heroBlurb = new TextLabel
        {
            PointSize = 17f,
            TextColor = UiTheme.TextMuted,
            HorizontalAlignment = HorizontalAlignment.Begin,
            MultiLine = true,
            Ellipsis = true,
            Padding = new Extents(4, 4, 2, 2),
        };
        for (var i = 0; i < _heroShots.Length; i++)
        {
            _heroShots[i] = new ImageView
            {
                FittingMode = FittingModeType.ScaleToFill,
                SynchronousLoading = false,
                WidthResizePolicy = ResizePolicyType.Fixed,
                HeightResizePolicy = ResizePolicyType.Fixed,
            };
            _heroShots[i].Hide();
        }
        _footer = new TextLabel
        {
            Text = LibraryEditionPages.FooterTabs,
            PointSize = 16f,
            TextColor = UiTheme.TextMuted,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            BackgroundColor = UiTheme.Header,
        };
        _controllerStatus = new TextLabel
        {
            Text = "",
            PointSize = 13f,
            TextColor = UiTheme.TextMuted,
            HorizontalAlignment = HorizontalAlignment.End,
            VerticalAlignment = VerticalAlignment.Center,
            Ellipsis = true,
            BackgroundColor = Color.Transparent,
        };

        _shell.Add(_heroBackdrop);
        _root.Add(_heroDim);
        _root.Add(_listScrim);
        _listScrim.Hide();
        _root.Add(_title);
        _root.Add(_subtitle);
        for (var i = 0; i < PageCount; i++)
        {
            var tab = new TextLabel { PointSize = 20f, HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center, TextColor = UiTheme.TextMuted,
                BackgroundColor = UiTheme.Header, Ellipsis = true };
            _tabs.Add(tab); _root.Add(tab);
        }
        _root.Add(_empty);
        _root.Add(_previewPanel);
        _root.Add(_list);
        _root.Add(_heroTitle);
        _root.Add(_heroHint);
        _root.Add(_heroFacts);
        _root.Add(_heroBlurb);
        foreach (var shot in _heroShots)
            _root.Add(shot);
        _pageBody = new TextLabel
        {
            Text = "",
            PointSize = 26f,
            TextColor = UiTheme.TextPrimary,
            MultiLine = true,
            HorizontalAlignment = HorizontalAlignment.Begin,
            VerticalAlignment = VerticalAlignment.Top,
            Padding = new Extents(8, 8, 8, 8),
        };
        _root.Add(_footer);
        _root.Add(_controllerStatus);
        _root.Add(_pageBody);
        for (var i = 0; i < 13; i++)
        {
            var card = new TextLabel { PointSize = 25f, TextColor = UiTheme.TextPrimary,
                BackgroundColor = UiTheme.Panel, VerticalAlignment = VerticalAlignment.Center,
                Padding = new Extents(24, 16, 0, 0), Ellipsis = true };
            _optionCards.Add(card); _root.Add(card); card.Hide();
        }
        _optionHint = new TextLabel { PointSize = 20f, MultiLine = true, Ellipsis = true,
            TextColor = UiTheme.TextMuted, BackgroundColor = UiTheme.Panel,
            Padding = new Extents(24, 24, 12, 12) };
        _root.Add(_optionHint); _optionHint.Hide();
        _pageBody.Hide();
        _empty.Hide();
        _heroBackdrop.Hide();

        EnsureRows();
        BuildShelf();
        BuildSettings();
    }

    internal View Root => _shell;
    internal IReadOnlyList<GameEntry> Games => _games;
    internal bool HasGames => _games.Count > 0;
    internal int Page => _page;
    internal int OptionRow => _optionRow;
    internal bool IsEditing => _editing;
    internal bool IsAboutOpen => _aboutOpen;
    internal int SelectedIndex => _selected;

    internal GameEntry? SelectedGame => OnShelf ? _collection.Selected :
        _selected >= 0 && _selected < _games.Count ? _games[_selected] : null;

    internal void SetRenderFooter(string profileLabel, string romSourceLabel)
    {
        if (_profileLabel == profileLabel && _romLabel == romSourceLabel) return;
        _profileLabel = profileLabel;
        _romLabel = romSourceLabel;
        PaintChrome();

    }

    internal void MovePage(int delta)
    {
        if (_aboutOpen) return;
        if (ChoosingOption) { MoveRow(delta); return; }
        if (OnShelf) { ShelfMove(delta, 0); return; }
        BackFocused = false;
        if (_page == PageVideo && (_videoCategory.HasValue || _gameVideoEditor))
        {
            _confirmVideoUntil = 0;
            _optionRow = TvNavigation.Page(_optionRow, delta, VideoOptionCount(), VideoPageSize);
            PaintChrome();
            return;
        }
        CancelEdit();
        _aboutOpen = false;
        _fromShelfEditor = false;
        _confirmVideoUntil = 0;
        _videoCategory = null;
        _gameVideoEditor = false;
        _notice = "";
        _page = LibraryEditionPages.Step(_page, delta);
        if (OnShelf) FocusGames(keepRows: true);
        _optionRow = 0;
        PaintChrome();
        AfterChromeChanged();
    }

    internal void ShowPage(int page)
    {
        BackFocused = false;
        _confirmExit = false;
        _choosingLanguage = false;
        _selector = null;
        CancelEdit();
        _aboutOpen = false;
        _fromShelfEditor = false;
        _confirmVideoUntil = 0;
        _videoCategory = null;
        _gameVideoEditor = false;
        _notice = "";
        _searching = false;
        _page = page is < 0 or >= PageCount ? 0 : LibraryEditionPages.Normalize(page);
        _optionRow = 0;
        PaintChrome();
        AfterChromeChanged();
    }

    internal void ShowAbout()
    {
        if (_page != PageMenu)
            return;
        _aboutOpen = true;
        PaintChrome();
        AfterChromeChanged();
    }

    internal bool LeavePage()
    {
        BackFocused = false;
        if (OnShelf) return ShelfBack();
        if (ChoosingOption)
        {
            _choosingLanguage = false;
            _selector = null;
            _confirmVideoUntil = 0;
            PaintChrome();
            return true;
        }
        if (_confirmVideoUntil > Environment.TickCount64)
        {
            _confirmVideoUntil = 0;
            PaintChrome();
            return true;
        }
        _confirmVideoUntil = 0;
        if (_aboutOpen)
        {
            _aboutOpen = false;
            PaintChrome();
            AfterChromeChanged();
            return true;
        }

        if (_page == PageVideo && _gameVideoEditor)
        {
            _gameVideoEditor = false;
            if (_fromShelfEditor)
            {
                ShowPage(PageGames);
                FocusGames(keepRows: true);
                return true;
            }
            _optionRow = VideoCategories.Length + 2;
            PaintChrome();
            AfterChromeChanged();
            return true;
        }
        if (_page == PageVideo && _videoCategory.HasValue)
        {
            _optionRow = (int)_videoCategory.Value;
            _videoCategory = null;
            PaintChrome();
            AfterChromeChanged();
            return true;
        }
        ShowPage(PageGames);
        FocusGames(keepRows: true);
        return true;
    }

    internal void MoveRow(int delta)
    {
        _confirmVideoUntil = 0;
        if (ChoosingOption)
        {
            MoveSetting(ref _choice, delta, _choices.Length);
            return;
        }
        if (OnShelf) { ShelfMove(0, delta); return; }
        if (_aboutOpen)
            return;

        if (_page == PageGames)
        {
            MoveSelection(delta);
            return;
        }

        _notice = "";
        var count = _page switch
        {
            PageNet => 5,
            PageVideo => VideoOptionCount(),
            PageCovers => 6,
            PageStorage => 7,
            PageMenu => 6,
            _ => 0,
        };
        if (count <= 0)
            return;
        MoveSetting(ref _optionRow, delta, count);
    }

    private void MoveSetting(ref int row, int delta, int count)
    {
        int next = TvNavigation.SettingsStep(BackFocused ? -1 : row, delta, count);
        BackFocused = next < 0;
        if (!BackFocused) row = next;
        PaintChrome();
    }

    internal void SetControllerStatus(string status)
    {
        if (_controllerStatus.Text == status)
            return;
        _controllerStatus.Text = status;
    }

    private void AfterChromeChanged()
    {
        if (_page != PageGames) ResetPreview();
        ApplyPageVisuals();
        Layout(_lastSize.Width > 0 ? _lastSize : Window.Instance.WindowSize);
    }

    private void PaintChrome()
    {
        if (OnShelf) { _root.Hide(); PaintShelf(); return; }
        _shelf.Hide();
        _sample.Hide();
        _root.Show();
        var tabs = new[] { UiStrings.TabGames, UiStrings.TabNet, UiStrings.TabVideo, UiStrings.TabCovers, UiStrings.TabStorage, UiStrings.TabMenu };
        _title.Text = _page == PageGames ? UiStrings.GamesCount(_games.Count) +
            (_games.Count > 0 ? $"   ·   {_selected + 1}/{_games.Count}" : "") : HostEdition.ProductName + "  /  " + tabs[_page];
        for (var i = 0; i < _tabs.Count; i++)
        {
            var tab = _tabs[i];
            if (!LibraryEditionPages.IsPageAvailable(i))
            {
                tab.Hide();
                continue;
            }

            tab.Show();
            tab.Text = i == PageGames ? "←  " + UiStrings.Back : tabs[i];
            var focused = BackFocused ? i == PageGames : i == _page;
            tab.BackgroundColor = focused ? UiTheme.RowSelected : UiTheme.Header;
            tab.TextColor = focused ? UiTheme.TextPrimary : UiTheme.TextMuted;
            tab.BorderlineWidth = focused ? (BackFocused ? 5f : 2f) : 0f;
            tab.BorderlineColor = UiTheme.FocusBorder; tab.Raise();
        }
        _subtitle.Text = "";

        foreach (var card in _optionCards) card.Hide();
        _optionHint.Hide();
        var games = _page == 0;
        if (games)
        {
            _pageBody.Hide();
            if (_games.Count == 0)
            {
                _empty.Text = EmptyLibraryText();
                _empty.Show();
                _list.Hide();
                _previewPanel.Hide();
                _heroTitle.Hide();
                _heroHint.Hide();
                SetHeroMetaVisible(false);
                _listScrim.Hide();
            }
            else
            {
                _empty.Hide();
                _list.Show();
                _previewPanel.Show();
                _heroTitle.Show();
                _heroHint.Show();
                SetHeroMetaVisible(CinematicLibrary);
                _previewPanel.Raise();
            }

            _footer.Text = string.IsNullOrEmpty(_notice) ? UiStrings.FooterGames : _notice + "   •   " + UiStrings.FooterGames;
            return;
        }

        if (_page == PageVideo)
        {
            _pageBody.Hide();
            _empty.Hide(); _list.Hide(); _previewPanel.Hide();
            _heroTitle.Hide(); _heroHint.Hide(); SetHeroMetaVisible(false); _listScrim.Hide();
            _footer.Text = _selector.HasValue ? UiStrings.FooterChoice
                : _videoCategory.HasValue || _gameVideoEditor
                ? $"{UiStrings.Choose}    {UiStrings.Pages}    {UiStrings.ConfirmKey}    {UiStrings.GoBack}"
                : UiStrings.FooterSettingsRow;
            PaintVideoOptions();
            return;
        }

        _empty.Hide();
        _list.Hide();
        _previewPanel.Hide();
        _heroTitle.Hide();
        _heroHint.Hide();
        SetHeroMetaVisible(false);
        _listScrim.Hide();
        _pageBody.Show();
        _pageBody.BackgroundColor = UiTheme.Panel;
        _pageBody.TextColor = UiTheme.TextPrimary;
        _pageBody.Raise();

        if (_choosingLanguage)
        {
            PaintLanguages();
            return;
        }

        if (_aboutOpen)
        {
            _pageBody.Text = LibraryUiStore.AboutText();
            _footer.Text = UiStrings.FooterAbout;
            return;
        }

        _footer.Text = _editing
            ? UiStrings.FooterNetEdit(_optionRow == 2)
            : UiStrings.FooterSettingsRow;

        string Mark(int i, string text) => text;

        if (_page == PageNet)
        {
            var ip = _editing && _optionRow == 1
                ? FormatIp(editing: true)
                : FormatIp(editing: false);
            var port = _editing && _optionRow == 2 ? _editPort : CurrentPort();
            _pageBody.Text =
                Mark(0, UiStrings.RowNetSource + " — " + _romLabel) + "\n\n"
                + Mark(1, UiStrings.RowNetIp + " — " + ip) + "\n\n"
                + Mark(2, UiStrings.RowNetPort + " — " + port) + "\n\n"
                + Mark(3, UiStrings.RowNetRefresh) + "\n\n"
                + Mark(4, UiStrings.RowNetTest) + "\n\n"
                + (_editing
                    ? (_optionRow == 1
                        ? Pick("←→ Escolha o grupo entre colchetes.", "←→ Select the group in brackets.", "←→ Elige el grupo entre corchetes.")
                        : Pick("Porta de 1 a 65535.", "Port from 1 to 65535.", "Puerto de 1 a 65535."))
                    : "Pasta de ROMs: no PC abra http://IP:porta/\n"
                      + CatalogStatus()
                      + "\nOK Testar = pasta no PC · OK Atualizar = lista de jogos.");
        }
        else if (_page == PageCovers)
        {
            _pageBody.Text =
                Mark(0, UiStrings.RowCovers + " — " + LibraryUiStore.CoverLabel) + "\n\n"
                + Mark(1, UiStrings.RowCoverLayout + " — " + LibraryUiStore.CoverLayoutLabel) + "\n\n"
                + Mark(2, UiStrings.RowSelectedCover) + "\n\n"
                + Mark(3, UiStrings.RowRefreshCovers) + "\n\n"
                + Mark(4, UiStrings.RowCancelCovers) + "\n\n"
                + Mark(5, UiStrings.RowClearCoverCache) + "\n\n"
                + UiStrings.CoverPageHint + "\n\n" + _notice;
        }
        else if (_page == PageStorage)
        {
            _pageBody.Text =
                Mark(0, UiStrings.RowCacheLimit + " — " + RomCacheSettings.LimitLabel) + "\n\n"
                + Mark(1, UiStrings.RowCacheDest + " — " + RomCacheSettings.DestinationLabel) + "\n\n"
                + Mark(2, UiStrings.RowCacheLru + " — " + UiStrings.OnOff(RomCacheSettings.LruEnabled)) + "\n\n"
                + Mark(3, UiStrings.RowCacheResume + " — " + UiStrings.OnOff(RomCacheSettings.ResumeEnabled)) + "\n\n"
                + Mark(4, UiStrings.RowCacheEvictHalf) + "\n\n"
                + Mark(5, UiStrings.RowCachePrunePartials) + "\n\n"
                + Mark(6, UiStrings.RowCachePruneAllIncomplete) + "\n\n"
                + (string.IsNullOrEmpty(_notice) ? UiStrings.StoragePageHint : _notice);
        }
        else if (_page == PageMenu)
        {
            _pageBody.Text =
                Mark(0, UiStrings.RowAutoRefresh + " — " + LibraryUiStore.AutoRefreshLabel) + "\n\n"
                + Mark(1, UiStrings.MenuLanguage + " — " + UiLocale.DisplayName) + "\n\n"
                + Mark(2, UiStrings.MenuSaveChanges) + "\n\n"
                + Mark(3, UiStrings.MenuAbout) + "\n\n"
                + Mark(4, ControllerModes.Name(0) + " — " + ControllerModes.GlobalLabel(0)) + "\n\n"
                + Mark(5, ControllerModes.Name(1) + " — " + ControllerModes.GlobalLabel(1)) + "\n\n"
                + (_optionRow >= 4 ? ControllerModes.Hint : string.IsNullOrEmpty(_notice) ? UiStrings.MenuHint : _notice);
        }
        var parts = _pageBody.Text.Split(new[] { "\n\n" }, StringSplitOptions.None);
        var count = _page switch
        {
            PageNet => 5,
            PageVideo => VideoPageSize,
            PageCovers => 6,
            PageStorage => 7,
            PageMenu => 6,
            _ => 4,
        };
        _pageBody.Hide();
        for (var i = 0; i < count; i++)
        {
            var card = _optionCards[i];
            var focused = i == _optionRow;
            PaintSetting(i, parts[i], focused);
            SetCardInset(i);
        }
        _optionHint.Text = _page == PageStorage
            ? StorageSidePanel()
            : string.Join("\n", parts, count, parts.Length - count)
              + (_page == PageNet && !string.IsNullOrEmpty(_notice) ? "\n" + _notice : "");
        _optionHint.Show(); _optionHint.Raise();
    }

    private static readonly VideoCategory[] VideoCategories =
        { VideoCategory.Image, VideoCategory.Graphics, VideoCategory.Effects, VideoCategory.Performance };

    private static string CategoryName(VideoCategory category) => category switch
    {
        VideoCategory.Image => UiLocale.Pick("Imagem", "Image", "Imagen"),
        VideoCategory.Graphics => UiLocale.Pick("Gráficos", "Graphics", "Gráficos"),
        VideoCategory.Effects => UiLocale.Pick("Filtros e efeitos", "Filters and effects", "Filtros y efectos"),
        _ => UiLocale.Pick("Desempenho", "Performance", "Rendimiento"),
    };

    private bool CanEditFavorite => _collection.Index >= 0 && _collection.Index == _selected;

    private int VideoOptionCount() => _gameVideoEditor ? GameVideoProfileStore.EditorOptions.Length + 3 + (CanEditFavorite ? 1 : 0) : _videoCategory.HasValue
        ? VideoOptionCatalog.List(_videoCategory, false).Count(o => o.Id is not (VideoOptionId.Profile or VideoOptionId.Reset)) + 1
        : VideoCategories.Length + 3;

    private List<VideoOption> VideoRows() => VideoOptionCatalog.List(_videoCategory, false)
        .Where(o => o.Id is not (VideoOptionId.Profile or VideoOptionId.Reset)).ToList();

    private void PaintVideoOptions()
    {
        if (_selector is VideoOptionId selection)
        {
            var option = VideoOptionCatalog.Get(selection);
            _title.Text = option.Name() + "   /   " + (_gameVideoEditor ? SelectedGame?.DisplayName : "Global");
            int first = _choice / VideoPageSize * VideoPageSize;
            for (int i = 0; i < VideoPageSize; i++)
            {
                if (first + i >= _choices.Length) { _optionCards[i].Hide(); continue; }
                PaintSetting(i, _choices[first + i], first + i == _choice);
                SetCardInset(i);
            }
            _optionHint.Text = _confirmVideoUntil > Environment.TickCount64
                ? Pick("OK novamente para aplicar o perfil e substituir os ajustes gráficos. Voltar cancela.",
                    "Confirm again to replace graphics settings. Back cancels.", "OK para sustituir. Volver cancela.")
                : option.Description + "\n\n" + Pick("OK aplica  ·  Voltar cancela","OK applies  ·  Back cancels","OK aplica  ·  Volver cancela");
            _optionHint.Text += $"\n\n{_choice + 1} / {_choices.Length}";
            _optionHint.Show();
            _optionHint.Raise();
            PaintSample();
            return;
        }
        var count = VideoOptionCount();
        _optionRow = Math.Clamp(_optionRow, 0, count - 1);
        var start = (_optionRow / VideoPageSize) * VideoPageSize;
        var rows = VideoRows();
        string label(int i)
        {
            if (_gameVideoEditor)
            {
                if (i == 0) return UiLocale.Pick("Perfil do jogo", "Game profile", "Perfil del juego")
                    + " — " + (GameVideoProfileStore.EditorEnabled ? "On" : "Global");
                if (i == GameVideoProfileStore.EditorOptions.Length + 1)
                    return UiLocale.Pick("Restaurar padrões globais", "Restore global settings", "Restaurar ajustes globales");
                if (i >= GameVideoProfileStore.EditorOptions.Length + 2)
                    return CanEditFavorite && i == GameVideoProfileStore.EditorOptions.Length + 2 ? FavoriteLabel : UiStrings.Back;
                var id = GameVideoProfileStore.EditorOptions[i - 1];
                if (id == VideoOptionId.TextureFixup && !GameVideoProfileStore.EditorUsesEnhancedResolution)
                    return VideoOptionCatalog.Get(id).Name() + " — " + Pick("Requer 2×", "Requires 2×", "Requiere 2×");
                return VideoOptionCatalog.Get(id).Name() + " — " + GameVideoProfileStore.EditorValue(id);
            }
            if (!_videoCategory.HasValue && i == VideoCategories.Length + 2)
                return UiLocale.Pick("Perfil do jogo selecionado", "Selected game profile", "Perfil del juego seleccionado");
            if (!_videoCategory.HasValue)
                return i < VideoCategories.Length ? CategoryName(VideoCategories[i]) :
                    VideoOptionCatalog.Get(i == VideoCategories.Length ? VideoOptionId.Profile : VideoOptionId.Reset).Label;
            return i < rows.Count ? rows[i].Label : UiStrings.Back;
        }
        for (var i = 0; i < VideoPageSize; i++)
        {
            var card = _optionCards[i];
            var index = start + i;
            if (index >= count) { card.Hide(); continue; }
            var focused = index == _optionRow;
            PaintSetting(i, label(index), focused);
            SetCardInset(i);
        }
        var description = !_videoCategory.HasValue || _optionRow >= rows.Count
            ? UiLocale.Pick("Selecione uma categoria ou perfil.", "Select a category or profile.", "Seleccione una categoría o perfil.")
            : rows[_optionRow].Description + "\n" + rows[_optionRow].Allowed;
        if (_gameVideoEditor)
            description = SelectedGame?.DisplayName ?? "";
        if (_videoCategory.HasValue && _optionRow < rows.Count)
            description += "\n" + (rows[_optionRow].Policy == VideoOptionPolicy.Immediate
                ? Pick("Aplicação imediata", "Immediate", "Aplicación inmediata")
                : Pick("Ao carregar o jogo", "On load", "Al cargar"));
        _title.Text = _gameVideoEditor ? Pick("Opções do jogo", "Game settings", "Ajustes del juego")
            : Pick("Configurações globais", "Global settings", "Ajustes globales") + "   /   " +
                (_videoCategory.HasValue ? CategoryName(_videoCategory.Value) : UiStrings.TabVideo);
        if (_gameVideoEditor && _optionRow >= 1 && _optionRow <= GameVideoProfileStore.EditorOptions.Length)
        {
            var option = VideoOptionCatalog.Get(GameVideoProfileStore.EditorOptions[_optionRow - 1]);
            description += "\n" + option.Description + "\nGlobal · " + option.Value();
        }
        if (!_gameVideoEditor && !_videoCategory.HasValue)
        {
            description = _optionRow < VideoCategories.Length
                ? "GPU NEON   •   NUI / DALi\n" + UiStrings.RowVideoEnhancedResolution + " · " +
                    VideoCoreSettingsStore.EnhancedResolutionLabel(RenderProfileStore.Current) + "\n" +
                    UiStrings.RowVideoSampling + " · " + VideoUpscaleStore.Label
                : _optionRow == VideoCategories.Length ? VideoOptionCatalog.Get(VideoOptionId.Profile).Description
                : _optionRow == VideoCategories.Length + 1 ? VideoOptionCatalog.Get(VideoOptionId.Reset).Description
                : SelectedGame?.DisplayName ?? UiStrings.NoRoms;
        }
        if (_confirmVideoUntil > Environment.TickCount64)
            description = Pick("OK novamente para substituir os ajustes. Voltar cancela.",
                "Press OK again to overwrite settings. Back cancels.", "OK para sustituir. Volver cancela.");
        PaintSample();
        _optionHint.Text = description + $"\n\n{start / VideoPageSize + 1}/{(count + VideoPageSize - 1) / VideoPageSize}";
        _optionHint.Show(); _optionHint.Raise();
    }

    internal VideoOptionId? ActivateVideoSelection()
    {
        AppliedChoice = false;
        if (_selector is VideoOptionId selection)
        {
            if (selection == VideoOptionId.Profile && _confirmVideoUntil <= Environment.TickCount64)
            {
                _confirmVideoUntil = Environment.TickCount64 + 6000;
                PaintChrome();
                return null;
            }
            ApplyChoice(selection);
            return _gameVideoEditor ? null : selection;
        }
        var confirm = _gameVideoEditor ? _optionRow == GameVideoProfileStore.EditorOptions.Length + 1
            : !_videoCategory.HasValue && _optionRow == VideoCategories.Length + 1;
        if (confirm && _confirmVideoUntil <= Environment.TickCount64)
        {
            _confirmVideoUntil = Environment.TickCount64 + 6000;
            PaintChrome();
            return null;
        }
        _confirmVideoUntil = 0;
        if (_gameVideoEditor)
        {
            var count = GameVideoProfileStore.EditorOptions.Length;
            if (_optionRow == 0) GameVideoProfileStore.ToggleEditor();
            else if (_optionRow == count + 1) GameVideoProfileStore.ResetEditor();
            else if (_optionRow == count + 2 && CanEditFavorite)
            {
                ShowPage(PageGames);
                FocusGames(keepRows: true);
                ToggleShelfFavorite();
                return null;
            }
            else if (_optionRow >= count + 2) LeavePage();
            else
            {
                var id = GameVideoProfileStore.EditorOptions[_optionRow - 1];
                if (OpenSelector(id)) return null;
                if (id != VideoOptionId.TextureFixup || GameVideoProfileStore.EditorUsesEnhancedResolution)
                    GameVideoProfileStore.CycleEditor(id);
            }
            PaintChrome();
            return null;
        }
        if (!_videoCategory.HasValue)
        {
            if (_optionRow == VideoCategories.Length + 2)
            {
                if (SelectedGame is GameEntry game)
                {
                    GameVideoProfileStore.OpenEditor(game);
                    _gameVideoEditor = true;
                    _optionRow = 0;
                    PaintChrome();
                }
                return null;
            }
            if (_optionRow < VideoCategories.Length)
            {
                _videoCategory = VideoCategories[_optionRow];
                _optionRow = 0;
                PaintChrome();
                return null;
            }
            if (_optionRow == VideoCategories.Length) { OpenSelector(VideoOptionId.Profile); return null; }
            return VideoOptionId.Reset;
        }
        var rows = VideoRows();
        if (_optionRow >= rows.Count) { LeavePage(); return null; }
        var selected = rows[_optionRow].Id;
        return OpenSelector(selected) ? null : selected;
    }

    private static string StorageSidePanel()
    {
        try
        {
            var root = RomNetworkSettings.CacheRoot;
            var used = RomSmartCache.GetTotalBytes();
            var (complete, partial) = RomSmartCache.GetUsageBreakdown();
            var limit = RomSmartCache.GetLimitBytes(root);
            var bar = StorageBar(used, limit);
            var freeVol = RomStorageSpace.GetAvailableBytes(root);
            var lines = new List<string>
            {
                UiLocale.Pick("PCSX TV Smart Cache", "PCSX TV Smart Cache", "PCSX TV Smart Cache"),
                bar,
                $"{RomStorageSpace.FormatMegabytes(used)} / {RomStorageSpace.FormatMegabytes(limit)}",
                UiLocale.Pick(
                    $"Completos {RomStorageSpace.FormatMegabytes(complete)} · Parciais {RomStorageSpace.FormatMegabytes(partial)}",
                    $"Complete {RomStorageSpace.FormatMegabytes(complete)} · Partial {RomStorageSpace.FormatMegabytes(partial)}",
                    $"Completos {RomStorageSpace.FormatMegabytes(complete)} · Parciales {RomStorageSpace.FormatMegabytes(partial)}"),
                UiLocale.Pick(
                    $"Disco livre: {RomStorageSpace.FormatMegabytes(freeVol)}",
                    $"Free disk: {RomStorageSpace.FormatMegabytes(freeVol)}",
                    $"Disco libre: {RomStorageSpace.FormatMegabytes(freeVol)}"),
            };
            foreach (var e in RomSmartCache.ListEntries().Take(12))
            {
                var name = string.IsNullOrEmpty(e.Title) ? e.Id : e.Title;
                if (name.Length > 32)
                    name = name[..29] + "...";
                if (!e.Complete)
                    name += UiStrings.StoragePartialTag;
                lines.Add($"{name}  {RomStorageSpace.FormatMegabytes(e.Bytes)}");
            }

            return string.Join("\n", lines);
        }
        catch
        {
            return UiStrings.StoragePageHint;
        }
    }

    private static string StorageBar(long used, long limit)
    {
        if (limit <= 0)
            return "[--------------------]";
        var pct = (int)Math.Clamp(used * 20 / Math.Max(1L, limit), 0L, 20L);
        return "[" + new string('#', pct) + new string('-', 20 - pct) + "]";
    }

    internal void Notify(string text)
    {
        if (OnShelf)
        {
            _message.Text = text;
            _noticeUntil = Environment.TickCount64 + 4500;
            if (!LibraryUiStore.ListView) _information.Hide();
            return;
        }
        _notice = text;
        if (_page == 0)
            _footer.Text = text;
        else
            PaintChrome();
    }

    internal void RepaintCovers()
    {
        if (OnShelf) { if (_visible) PaintShelf(); return; }
        if (!_visible || _page != PageGames) return;
        _lastPreviewKey = "";
        PaintList();
        UpdateHero();
        UpdatePreview();
    }

    /// <summary>Fim de prefetch automático — sem resetar o bind do preview.</summary>
    internal void OnCoverPrefetchDone()
    {
        if (OnShelf) { if (_visible) PaintShelf(); return; }
        if (!_visible || _page != PageGames) return;
        RepaintCoverProgress();
        if (CoverArtUi.Ready(_previewArt))
            return;
        if (_previewShownPath != null && CoverArtPixmap.IsBound(_previewArt))
            return;
        var g = SelectedGame;
        if (g == null || !NetCoverCache.HasBoxCache(g.Value))
            return;
        _lastPreviewKey = "";
        UpdatePreview();
    }

    /// <summary>Progresso de download: não invalida preview em curso nem gera tempestade de HTTP.</summary>
    internal void RepaintCoverProgress()
    {
        if (OnShelf) { if (_visible) PaintShelf(); return; }
        if (!_visible || _page != PageGames) return;
        PaintList();
        RefreshCoverStatus();
    }
    internal bool ToggleNetEdit()
    {
        if (_page != 1 || _optionRow == 0)
            return false;
        if (_editing)
        {
            RomNetworkSettings.SetEndpoint(_oct[0], _oct[1], _oct[2], _oct[3], _editPort);
            _editing = false;
            PaintChrome();
            return true;
        }

        RomNetworkSettings.ReadEndpoint(out _oct[0], out _oct[1], out _oct[2], out _oct[3], out _editPort);
        _editing = true;
        _editPart = 0;
        PaintChrome();
        return false;
    }

    internal void CancelEdit()
    {
        if (!_editing)
            return;
        _editing = false;
        PaintChrome();
    }

    internal void AdjustEdit(int valueDelta, int partDelta)
    {
        if (!_editing)
            return;
        if (_optionRow == 1)
        {
            if (partDelta != 0)
                _editPart = (_editPart + partDelta + 4) % 4;
            if (valueDelta != 0)
                _oct[_editPart] = _oct[_editPart] + valueDelta < 0
                    ? 0
                    : _oct[_editPart] + valueDelta > 255
                        ? 255
                        : _oct[_editPart] + valueDelta;
        }
        else
        {
            var step = valueDelta + partDelta * 10;
            if (step != 0)
                _editPort = _editPort + step < 1 ? 1 : _editPort + step > 65535 ? 65535 : _editPort + step;
        }

        PaintChrome();
    }

    private string FormatIp(bool editing)
    {
        if (!editing && !_editing)
        {
            RomNetworkSettings.ReadEndpoint(out var a, out var b, out var c, out var d, out _);
            return $"{a}.{b}.{c}.{d}";
        }

        var parts = new string[4];
        for (var i = 0; i < 4; i++)
            parts[i] = editing && i == _editPart ? "[" + _oct[i] + "]" : _oct[i].ToString();
        return string.Join(".", parts);
    }

    private static int CurrentPort()
    {
        RomNetworkSettings.ReadEndpoint(out _, out _, out _, out _, out var port);
        return port;
    }

    private static string EmptyLibraryText()
    {
        if (!RomNetworkSettings.NetworkEnabled)
            return "Nenhum jogo local encontrado.\nConecte um USB ou configure a fonte na aba REDE.";
        var err = RomHttpCatalog.LastError;
        if (!string.IsNullOrEmpty(err))
            return "Sem jogos na rede.\n\n" + err + "\n" + RomNetworkSettings.BaseUrl;
        return "O servidor nao tem jogos.\n" + RomNetworkSettings.BaseUrl;
    }

    private static string CatalogStatus()
    {
        if (!RomNetworkSettings.NetworkEnabled)
            return "Catalogo: desligado (fonte local).";
        var err = RomHttpCatalog.LastError;
        var summary = RomHttpCatalog.StatusSummary();
        if (!string.IsNullOrEmpty(summary))
            return summary + (string.IsNullOrEmpty(err) ? "" : "\n" + err);
        if (!string.IsNullOrEmpty(err))
            return "Catalogo: " + err;
        return "Catalogo pedido a " + RomNetworkSettings.BaseUrl;
    }

    internal void RefreshNetPage()
    {
        _notice = "";
        PaintChrome();
    }

    internal void RefreshVideoPage()
    {
        _notice = "";
        PaintChrome();
    }

    internal void RefreshMenuPage()
    {
        if (_page != PageMenu && _page != PageCovers)
            return;
        PaintChrome();
    }

    internal void RefreshStoragePage()
    {
        if (_page != PageStorage)
            return;
        PaintChrome();
    }

    internal void SetGames(IReadOnlyList<GameEntry> games, bool force = false)
    {
        var keep = SelectedGame?.Path;
        if (force)
            foreach (var tile in _tiles) tile.Clear();
        if (!force && games.Count == _games.Count && System.Linq.Enumerable.SequenceEqual(games, _games)) { if (games.Count == 0) PaintChrome(); return; }
        if (OnShelf && _games.Count == 0 && games.Count > 0 && !_searching && _zone == 3) _zone = 2;
        _games = games;
        _collection.SetGames(games, keep);
        _prefetchAt = 0;
        _selected = 0;
        if (!string.IsNullOrEmpty(keep))
        {
            for (var i = 0; i < games.Count; i++)
            {
                if (games[i].Path == keep)
                {
                    _selected = i;
                    break;
                }
            }
        }

        if (_gameVideoEditor && SelectedGame?.Path != keep)
        {
            _selector = null;
            _gameVideoEditor = false;
            _fromShelfEditor = false;
            _confirmVideoUntil = 0;
            _optionRow = 0;
        }
        _title.Text = games.Count == 0 ? UiStrings.LibraryTitle : UiStrings.GamesCount(games.Count);

        if (games.Count == 0)
        {
            ResetPreview();
            _empty.Text = EmptyLibraryText();
            _empty.Show();
            _list.Hide();
            _previewPanel.Hide();
            _heroTitle.Hide();
            _heroHint.Hide();
            SetHeroMetaVisible(false);
            _footer.Show();
        }
        else
        {
            _empty.Hide();
            _list.Show();
            _previewPanel.Show();
            _heroTitle.Show();
            _heroHint.Show();
            SetHeroMetaVisible(CinematicLibrary);
        }

        PaintChrome();
        ApplyPageVisuals();
        try
        {
            Layout(Window.Instance.WindowSize);
        }
        catch (Exception ex)
        {
            HostDiag.Fail("picker-set-games", ex);
        }
    }

    private bool CinematicLibrary => _page == PageGames && _games.Count > 0;

    private void ApplyPageVisuals()
    {
        _root.BackgroundColor = Color.Transparent;
        EnsureShellBackground();

        if (CinematicLibrary)
        {
            _title.BackgroundColor = UiTheme.OplBar;
            _subtitle.BackgroundColor = UiTheme.OplBar;
            _footer.BackgroundColor = UiTheme.OplBar;
            _listScrim.Show();
            _heroTitle.Show();
            _heroHint.Show();
            _subtitle.TextColor = UiTheme.TextMuted;
            _empty.TextColor = UiTheme.OplList;
            _footer.TextColor = UiTheme.TextMuted;
            _heroTitle.TextColor = UiTheme.OplSelected;
            _previewFrame.BackgroundColor = Color.Transparent;
            _previewFrame.BorderlineWidth = 1f;
            _previewFrame.BorderlineColor = UiTheme.OplFrameBorder;
            _previewMat.Opacity = 0.65f;
            _previewMat.Show();
            _heroDim.Opacity = 0.12f;
        }
        else
        {
            _title.BackgroundColor = UiTheme.OplBar;
            _subtitle.BackgroundColor = UiTheme.OplBar;
            _footer.BackgroundColor = UiTheme.OplBar;
            _listScrim.Hide();
            _subtitle.TextColor = UiTheme.TextMuted;
            _empty.TextColor = UiTheme.TextMuted;
            _footer.TextColor = UiTheme.TextMuted;
            _pageBody.TextColor = UiTheme.TextPrimary;
            _previewFrame.BackgroundColor = UiTheme.Panel;
            _previewFrame.BorderlineWidth = 2f;
            _previewFrame.BorderlineColor = UiTheme.FocusBorder;
            _previewMat.Hide();
            _heroDim.Opacity = 0.22f;
        }
    }

    internal void Tick()
    {
        if (_visible && _confirmVideoUntil != 0 && Environment.TickCount64 >= _confirmVideoUntil)
        {
            _confirmVideoUntil = 0;
            PaintChrome();
        }
        if (_visible && OnShelf)
        {
            var tick = Environment.TickCount64;
            if (tick >= _clockAt)
            {
                _clockAt = tick + 10000;
                _clock.Text = DateTime.Now.ToString("HH:mm");
            }
            if (_noticeUntil != 0 && tick >= _noticeUntil) { _message.Text = ""; _noticeUntil = 0; _information.Show(); }
            foreach (var tile in _tiles)
                if (tile.Key != null && CoverArtPixmap.HasDisplayUrl(tile.Cover) && !tile.Cover.IsResourceReady())
                    CoverArtPixmap.Nudge(tile.Cover);
            if (_listCoverAt != 0 && tick >= _listCoverAt)
            {
                _listCoverAt = 0;
                if (LibraryUiStore.ListView) PaintShelf();
            }
            if (_collection.Index >= 0 && tick >= _prefetchAt && LibraryUiStore.CoverArtEnabled && !CoverPipeline.Busy)
            {
                _prefetchAt = tick + 15000;
                foreach (var page in _collection.CoverPages(_coverWindow.first, ShelfSize))
                {
                    var missing = page.Where(NetCoverCache.NeedsBoxDownload).ToArray();
                    if (missing.Length == 0) continue;
                    if (CoverPipeline.TryStart(missing, _ =>
                    {
                        OnCoverPrefetchDone();
                        if (_prefetchAt > Environment.TickCount64 + 350) _prefetchAt = 0;
                    }, automatic: true, onProgress: RepaintCoverProgress)) break;
                }
            }
            return;
        }
        if (!_visible || _page != PageGames || _games.Count == 0) return;
        var now = Environment.TickCount64;
        if (_page == PageGames)
        {
            foreach (var row in _rows)
            {
                if (row.ArtKey.Length > 0 && CoverArtPixmap.HasDisplayUrl(row.Art))
                {
                    if (!row.Art.IsResourceReady())
                        CoverArtPixmap.Nudge(row.Art);
                    CoverArtPixmap.PresentIfBound(row.Art, row.Initial);
                }
            }
        }

        if (_previewShownPath != null)
        {
            if (CoverArtPixmap.HasDisplayUrl(_previewArt))
            {
                if (!_previewArt.IsResourceReady())
                    CoverArtPixmap.Nudge(_previewArt);
                CoverArtPixmap.PresentIfBound(_previewArt, _previewInitial);
            }
            else if (now >= _coverBindRetryAt
                     && !CoverArtPixmap.HasDisplayUrl(_previewArt)
                     && !CoverArtUi.Ready(_previewArt))
            {
                _coverBindRetryAt = now + 4000;
                var sel = SelectedGame;
                if (sel != null && _previewShownPath != null)
                {
                    _lastPreviewKey = "";
                    UpdatePreview();
                }
            }

            if (CoverArtUi.Ready(_previewArt))
            {
                SetPreviewLoading(false);
                _previewDeadline = 0;
                RefreshCoverStatus();
            }

            RefreshPreviewMatVisibility();
        }
        else if (_previewLoading && _previewDeadline != 0 && CoverArtUi.Ready(_previewArt))
        {
            SetPreviewLoading(false);
            _previewDeadline = 0;
            RefreshCoverStatus();
        }
        else if (_previewLoading && _previewDeadline != 0 && now >= _previewDeadline)
        {
            SetPreviewLoading(false);
            _previewDeadline = 0;
            if (!CoverArtPixmap.IsBound(_previewArt))
                HostDiag.Note("cover timeout: " + _previewShownPath);
        }
        if (_previewLoading && now % 250 < 60) _previewSpinner.Step();
        RefreshCoverStatus();
        if (now >= _prefetchAt)
        {
            var g = SelectedGame;
            var coverWork = g != null && LibraryUiStore.CoverArtEnabled && CoverWorkPending(g.Value);
            _prefetchAt = now + (coverWork ? 5000 : 30_000);
            if (coverWork)
                PrefetchSelectedCover();
            else if (g != null)
                PrefetchSelectedCatalog();
        }
    }

    private static bool CoverWorkPending(GameEntry entry) =>
        NetCoverCache.NeedsBoxDownload(entry) ||
        (LibraryUiStore.CoverLayout == CoverArtLayout.Disc && NetCoverCache.NeedsDiscRaster(entry)) ||
        (LibraryUiStore.CoverLayout == CoverArtLayout.JewelCase &&
         (NetCoverCache.NeedsJewelRaster(entry) || NetCoverCache.ResolveJewel(entry) == null));

    internal void MoveSelection(int delta)
    {
        if (_games.Count == 0)
            return;
        _selected = WrapIndex(_selected + delta);
        PaintList();
        UpdateHero();
        UpdatePreview();
        _prefetchAt = Environment.TickCount64 + 350;
    }

    private void PrefetchSelectedCover()
    {
        var g = SelectedGame;
        if (!_visible || _page != PageGames || g == null || !LibraryUiStore.CoverArtEnabled) return;
        var entry = g.Value;
        var needBox = NetCoverCache.NeedsBoxDownload(entry);
        var needDisc = LibraryUiStore.CoverLayout == CoverArtLayout.Disc && NetCoverCache.NeedsDiscRaster(entry);
        var needJewel = LibraryUiStore.CoverLayout == CoverArtLayout.JewelCase &&
                        (NetCoverCache.NeedsJewelRaster(entry) || NetCoverCache.ResolveJewel(entry) == null);

        if ((needDisc || needJewel) && !needBox)
            QueueLocalCoverRaster(entry, needDisc, needJewel);

        if (needBox && !CoverPipeline.Busy)
            CoverPipeline.TryStart(new[] { entry }, _ => OnCoverPrefetchDone(), automatic: true,
                onProgress: RepaintCoverProgress, highPriority: false);

        var neighbors = new List<GameEntry>(2);
        if (_games.Count > 1)
        {
            var prev = _games[WrapIndex(_selected - 1)];
            var next = _games[WrapIndex(_selected + 1)];
            if (NetCoverCache.NeedsBoxDownload(prev))
                neighbors.Add(prev);
            if (NetCoverCache.NeedsBoxDownload(next))
                neighbors.Add(next);
        }

        if (neighbors.Count > 0)
            CoverPipeline.TryStart(neighbors, _ => OnCoverPrefetchDone(), automatic: true, onProgress: RepaintCoverProgress);
    }

    private void QueueLocalCoverRaster(GameEntry entry, bool disc, bool jewel)
    {
        if (Interlocked.CompareExchange(ref _localRasterBusy, 1, 0) != 0)
            return;
        var path = entry.Path;
        new Thread(() =>
        {
            try
            {
                if (disc)
                    NetCoverCache.EnsureDiscRaster(path);
                if (jewel)
                    NetCoverCache.EnsureJewelRaster(path);
            }
            catch (Exception ex)
            {
                HostDiag.Fail("cover-local-raster", ex);
            }
            finally
            {
                Interlocked.Exchange(ref _localRasterBusy, 0);
            }

            ElmSharp.EcoreMainloop.PostAndWakeUp(() =>
            {
                if (!_visible || _page != PageGames)
                    return;
                UpdatePreview();
                RepaintCoverProgress();
                var stillDisc = LibraryUiStore.CoverLayout == CoverArtLayout.Disc && NetCoverCache.NeedsDiscRaster(entry);
                var stillJewel = LibraryUiStore.CoverLayout == CoverArtLayout.JewelCase &&
                                 (NetCoverCache.NeedsJewelRaster(entry) || NetCoverCache.ResolveJewel(entry) == null);
                if ((stillDisc || stillJewel) && !CoverPipeline.Busy && RomNetMaterializer.IsNetworkPath(path))
                {
                    CoverPipeline.TryStart(new[] { entry }, _ => OnCoverPrefetchDone(), automatic: true,
                        onProgress: RepaintCoverProgress, highPriority: false);
                }
            });
        })
        { IsBackground = true, Name = "cover-raster" }.Start();
    }

    internal void CompleteAnimationIfAny()
    {
    }

    internal void RefreshLocalizedChrome()
    {
        PaintChrome();
        AfterChromeChanged();
    }

    internal void Layout(Size2D size)
    {
        var w = (int)size.Width;
        var h = (int)size.Height;
        _lastSize = size;
        _root.Position = new Position(0, 0);
        _root.WidthSpecification = Math.Max(1, w);
        _root.HeightSpecification = Math.Max(1, h);
        _root.WidthResizePolicy = ResizePolicyType.Fixed;
        _root.HeightResizePolicy = ResizePolicyType.Fixed;

        var bodyTop = 108;
        var bodyH = Math.Max(200, h - bodyTop - (int)FooterH);
        var margin = Math.Max(24, w / 32);
        var cinematic = CinematicLibrary;
        _root.BackgroundColor = Color.Transparent;

        LayoutHeroLayer(w, h);
        LayoutShelf(w, h);
        if (OnShelf)
        {
            _root.Hide();
            if (_visible) EnsureShellBackground();
            return;
        }
        _root.Show();
        if (_page != PageGames)
        {
            LayoutSettings();
            if (_visible) EnsureShellBackground();
            return;
        }
        _subtitle.Show();
        _title.PixelSize = h < 800 ? 26 : 34;
        for (var i = 0; i < _tabs.Count; i++) _tabs[i].PixelSize = h < 800 ? 19 : 24;
        _title.PositionX = 0;
        _title.PositionY = 0;
        _title.WidthSpecification = Math.Max(w, 200);
        _title.HeightSpecification = 54;
        _subtitle.PositionX = 0;
        _subtitle.PositionY = 54;
        _subtitle.WidthSpecification = Math.Max(w, 200);
        _subtitle.HeightSpecification = 44;
        var tabWidth = Math.Max(1, (w - 2 * margin - (PageCount - 1) * 8) / PageCount);
        for (var i = 0; i < _tabs.Count; i++)
        {
            var tab = _tabs[i]; tab.Position = new Position(margin + i * (tabWidth + 8), 58);
            tab.WidthSpecification = tabWidth; tab.HeightSpecification = 42;
        }

        PreviewPanelSize(out var basePw, out var basePh);
        var listW = cinematic
            ? Math.Clamp((int)(w * 0.44f), 360, 860)
            : Math.Max(320, w - basePw - margin * 3);
        var listX = cinematic ? margin : w - listW - margin;
        var topY = bodyTop + (cinematic ? 12 : 24);
        ResolveCoverLayoutPixels(out var coverW, out var coverH);

        int pw;
        int ph;
        int framePad;
        const int frameBorder = 1;
        if (cinematic)
        {
            var rightColW = Math.Max(160, w - listW - margin * 3);
            var maxPreviewH = Math.Max(160, (int)(bodyH * 0.58f));
            var scale = Math.Min(
                rightColW / (float)Math.Max(1, coverW),
                maxPreviewH / (float)Math.Max(1, coverH));
            var artW = Math.Max(80, (int)(coverW * scale));
            var artH = Math.Max(80, (int)(coverH * scale));
            framePad = frameBorder;
            pw = artW + frameBorder * 2;
            ph = artH + frameBorder * 2;

            _listScrim.PositionX = 0;
            _listScrim.PositionY = bodyTop;
            _listScrim.WidthSpecification = listW + margin * 2;
            _listScrim.HeightSpecification = bodyH;
            _previewPanel.PositionX = listW + margin * 2 + Math.Max(0, (rightColW - pw) / 2);
            _previewPanel.PositionY = bodyTop + Math.Max(16, (int)(bodyH * 0.17f));
        }
        else
        {
            var maxArt = Math.Max(160, listX - margin * 2);
            var scale = Math.Min(
                maxArt / (float)Math.Max(1, coverW),
                (bodyH * 0.74f) / coverH);
            var artW = Math.Max(80, (int)(coverW * scale));
            var artH = Math.Max(80, (int)(coverH * scale));
            framePad = 4;
            pw = artW + frameBorder * 2 + framePad * 2;
            ph = artH + frameBorder * 2 + framePad * 2;
            _previewPanel.PositionX = margin;
            _previewPanel.PositionY = topY;
        }

        _previewPanel.WidthSpecification = pw;
        _previewPanel.HeightSpecification = ph;

        _previewFrame.PositionX = 0;
        _previewFrame.PositionY = 0;
        _previewFrame.WidthSpecification = pw;
        _previewFrame.HeightSpecification = ph;
        _previewFrame.BorderlineWidth = frameBorder;

        LayoutCoverSlot(_previewMat, _previewArt, _previewInitial, framePad, pw, ph, coverW, coverH);
        var innerW = Math.Max(8, pw - framePad * 2);
        var innerH = Math.Max(8, ph - framePad * 2);
        const int spinSize = 56;
        var spinX = framePad + Math.Max(0, (innerW - spinSize) / 2);
        var spinY = framePad + Math.Max(0, innerH / 2 - spinSize - 12);
        _previewSpinner.Layout(spinX, spinY, spinSize);
        _previewLoad.PositionX = framePad;
        _previewLoad.PositionY = spinY + spinSize + 8;
        _previewLoad.WidthSpecification = innerW;
        _previewLoad.HeightSpecification = 48;

        if (cinematic)
        {
            _heroTitle.PositionX = listW + margin * 2;
            _heroTitle.PositionY = _previewPanel.PositionY + ph + 12;
            _heroTitle.WidthSpecification = Math.Max(160, w - listW - margin * 3);
            _heroTitle.HeightSpecification = 70;
            _heroTitle.PointSize = h < 800 ? 25f : 34f;
            _heroTitle.HorizontalAlignment = HorizontalAlignment.Center;
            _heroHint.PositionX = listW + margin * 2;
            _heroHint.PositionY = _heroTitle.PositionY + 70;
            _heroHint.WidthSpecification = _heroTitle.WidthSpecification;
            _heroHint.HeightSpecification = 36;
            _heroHint.HorizontalAlignment = HorizontalAlignment.Center;
            _heroHint.Show();
            LayoutHeroCatalogPanel(cinematic, w, h, listW, margin);
        }
        else
        {
            SetHeroMetaVisible(false);
            _heroTitle.PositionX = margin;
            _heroTitle.PositionY = topY + ph + 12;
            _heroTitle.WidthSpecification = pw;
            _heroTitle.HeightSpecification = 64;
            _heroHint.PositionX = margin;
            _heroHint.PositionY = topY + ph + 76;
            _heroHint.WidthSpecification = pw;
            _heroHint.HeightSpecification = 72;
        }

        var rowH = Math.Max(25, Math.Min(72, (bodyH - 32) / VisibleRows - RowGap));
        var listHeight = VisibleRows * (rowH + RowGap) - RowGap;
        _list.PositionX = listX;
        _list.PositionY = topY;
        _list.WidthSpecification = listW;
        _list.HeightSpecification = listHeight;

        for (var i = 0; i < _rows.Count; i++)
        {
            var row = _rows[i];
            var y = i * (rowH + RowGap);
            row.Shell.PositionX = 0;
            row.Shell.PositionY = y;
            row.Shell.WidthSpecification = listW;
            row.Shell.HeightSpecification = rowH;
            row.FocusGlow.PositionX = -4;
            row.FocusGlow.PositionY = -2;
            row.FocusGlow.WidthSpecification = listW + 8;
            row.FocusGlow.HeightSpecification = rowH + 4;
            row.Row.PositionX = 0;
            row.Row.PositionY = 0;
            row.Row.WidthSpecification = listW;
            row.Row.HeightSpecification = rowH;
            var opl = cinematic;
            var tw = opl ? OplThumb : Thumb;
            row.ArtBg.PositionX = opl ? 4 : 6;
            row.ArtBg.PositionY = (rowH - tw) / 2;
            row.ArtBg.WidthSpecification = tw;
            row.ArtBg.HeightSpecification = tw;
            row.Art.PositionX = 0;
            row.Art.PositionY = 0;
            row.Art.WidthSpecification = tw;
            row.Art.HeightSpecification = tw;
            row.Initial.PositionX = 0;
            row.Initial.PositionY = 0;
            row.Initial.WidthSpecification = tw;
            row.Initial.HeightSpecification = tw;
            row.Title.PositionX = tw + (opl ? 10 : 16);
            row.Title.PositionY = 0;
            row.Title.WidthSpecification = Math.Max(80, listW - tw - (opl ? 20 : 28));
            row.Title.HeightSpecification = rowH;
            if (opl)
                row.ArtBg.Show();
        }

        _empty.PositionX = 32f;
        _empty.PositionY = h / 2 - 100;
        _empty.WidthSpecification = Math.Max(200, w - 64);
        _empty.HeightSpecification = 200;
        _footer.PositionX = 0;
        _footer.PositionY = (int)(h - FooterH);
        _footer.WidthSpecification = Math.Max(200, w);
        _footer.HeightSpecification = (int)FooterH;
        _controllerStatus.PositionX = 24;
        _controllerStatus.PositionY = (int)(h - FooterH - 28);
        _controllerStatus.WidthSpecification = Math.Max(200, w - 48);
        _controllerStatus.HeightSpecification = 26;
        _pageBody.PositionX = 80;
        _pageBody.PositionY = bodyTop + 36;
        _pageBody.WidthSpecification = Math.Max(200, w - 160);
        _pageBody.HeightSpecification = Math.Max(200, bodyH - 48);
        var optionW = (int)(w * .56f);
        var optionCount = _page switch
        {
            PageNet => 5,
            PageVideo => VideoPageSize,
            PageCovers => 6,
            PageStorage => 7,
            PageMenu => 6,
            _ => 4,
        };
        var optionH = Math.Max(28, Math.Min(72, (bodyH - 48) / optionCount - 6));
        for (var i = 0; i < _optionCards.Count; i++)
        {
            var card = _optionCards[i];
            card.Position = new Position(margin, bodyTop + 20 + i * (optionH + 8));
            card.WidthSpecification = optionW; card.HeightSpecification = optionH;
            card.PointSize = h < 800 ? 19f : 24f;
        }
        _optionHint.Position = new Position(margin * 2 + optionW, bodyTop + 20);
        _optionHint.WidthSpecification = Math.Max(100, w - optionW - margin * 3);
        _optionHint.HeightSpecification = Math.Max(100, bodyH - 48);

        if (_visible)
            EnsureShellBackground();
    }

    private void LayoutHeroLayer(int w, int h)
    {
        _heroBackdrop.Position = new Position(0, 0);
        _heroBackdrop.WidthSpecification = Math.Max(1, w);
        _heroBackdrop.HeightSpecification = Math.Max(1, h);

        _heroDim.Position = new Position(0, 0);
        _heroDim.WidthSpecification = Math.Max(1, w);
        _heroDim.HeightSpecification = Math.Max(1, h);
    }

    internal void Show()
    {
        _visible = true;
        _shell.Show();
        _root.Show();
        _heroBackdrop.Lower();
        _heroDim.Lower();
        _list.Raise();
        _previewPanel.Raise();
        _heroTitle.Raise();
        _listScrim.Lower();
        _list.Raise();
        _previewPanel.Raise();
        _title.Raise();
        _subtitle.Raise();
        _footer.Raise();
        _pageBody.Raise();
        PaintChrome();
        _controllerStatus.Show();
        _controllerStatus.Raise();
        Layout(Window.Instance.WindowSize);
        EnsureShellBackground();
    }

    internal void Hide() { _visible = false; ResetPreview(); _shell.Hide(); }

    internal void ReleaseHeavyAssets()
    {
        foreach (var tile in _tiles) tile.Clear();
        CoverArtUi.Clear(_chart);
        _lastSample = null;
        try
        {
            _heroBackdrop.Hide();
            CoverArtUi.Clear(_heroBackdrop);
            ResetPreview();
        }
        catch (Exception ex)
        {
            HostDiag.Fail("picker-assets", ex);
        }

        foreach (var row in _rows)
        {
            try
            {
                row.Art.Hide();
                row.Art.ResourceUrl = "";
            }
            catch
            {
                /* best-effort */
            }
        }

        foreach (var shot in _heroShots)
        {
            try
            {
                shot.Hide();
                shot.ResourceUrl = "";
            }
            catch
            {
                /* best-effort */
            }
        }
    }

    private void EnsureRows()
    {
        if (_rows.Count == VisibleRows)
            return;
        foreach (var r in _rows)
            _list.Remove(r.Shell);
        _rows.Clear();

        for (var i = 0; i < VisibleRows; i++)
        {
            var shell = new View { BackgroundColor = Color.Transparent };
            var glow = new View { BackgroundColor = UiTheme.FocusGlow, Opacity = 0f };
            var row = new View
            {
                BackgroundColor = UiTheme.Panel,
                BorderlineWidth = 1.5f,
                BorderlineColor = UiTheme.ShelfShadow,
            };
            var artBg = new View { BackgroundColor = UiTheme.Header };
            var art = new ImageView
            {
                FittingMode = FittingModeType.ShrinkToFit,
                SynchronousLoading = true,
                BackgroundColor = Color.Transparent,
            };
            var initial = new TextLabel
            {
                PointSize = 22f,
                TextColor = UiTheme.TextPrimary,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            };
            var title = new TextLabel
            {
                PointSize = 20f,
                TextColor = UiTheme.TextPrimary,
                HorizontalAlignment = HorizontalAlignment.Begin,
                VerticalAlignment = VerticalAlignment.Center,
                Ellipsis = true,
            };
            artBg.Add(initial);
            artBg.Add(art);
            row.Add(artBg);
            row.Add(title);
            shell.Add(glow);
            shell.Add(row);
            _list.Add(shell);
            _rows.Add(new ListRow
            {
                Shell = shell,
                FocusGlow = glow,
                Row = row,
                ArtBg = artBg,
                Art = art,
                Initial = initial,
                Title = title,
            });
        }
    }

    private int FirstVisibleIndex()
    {
        if (_games.Count <= VisibleRows)
            return 0;
        var start = _selected - VisibleRows / 2;
        return Math.Clamp(start, 0, _games.Count - VisibleRows);
    }

    private void PaintList()
    {
        if (_games.Count == 0)
            return;
        var first = FirstVisibleIndex();
        for (var slot = 0; slot < _rows.Count; slot++)
        {
            var row = _rows[slot];
            var gi = first + slot;
            if (gi < 0 || gi >= _games.Count)
            {
                row.Shell.Hide();
                continue;
            }

            row.Shell.Show();
            var entry = _games[gi];
            var focused = gi == _selected;
            var name = FriendlyName(entry.DisplayName);

            var opl = CinematicLibrary;
            row.Title.Text = focused ? "▷ " + name : name;
            row.Title.PointSize = _lastSize.Height < 800 ? (focused ? 19f : 17f) : (focused ? 25f : 21f);
            row.Title.TextColor = focused
                ? (opl ? UiTheme.OplSelected : UiTheme.TextPrimary)
                : (opl ? UiTheme.OplList : UiTheme.TextDim);
            if (opl)
            {
                row.Row.BackgroundColor = Color.Transparent;
                row.Row.BorderlineWidth = 0f;
                row.Row.Opacity = 1f;
                row.FocusGlow.Opacity = 0f;
                row.Row.BackgroundColor = focused ? UiTheme.RowSelected : UiTheme.Panel;
                row.Row.BorderlineWidth = focused ? 2f : 0f;
                row.Row.BorderlineColor = UiTheme.FocusBorder;
                row.FocusGlow.BackgroundColor = UiTheme.FocusGlow;
                row.ArtBg.Show();
                PaintListThumb(row, entry);
            }
            else
            {
                row.Row.BackgroundColor = focused ? UiTheme.RowSelected : UiTheme.Panel;
                row.Row.BorderlineWidth = focused ? 4f : 1.5f;
                row.Row.BorderlineColor = focused ? UiTheme.FocusRing : UiTheme.ShelfShadow;
                row.Row.Opacity = focused ? 1f : 0.72f;
                row.FocusGlow.Opacity = focused ? 1f : 0f;
                row.ArtBg.Show();
                PaintListThumb(row, entry);
            }
        }
    }

    private static void PaintListThumb(ListRow row, GameEntry entry)
    {
        var artPath = CoverPath(entry, NetCoverCache.Tier.Thumb);
        var key = (artPath ?? "") + "|" + entry.Path;
        if (string.Equals(row.ArtKey, key, StringComparison.Ordinal) && CoverArtUi.Ready(row.Art))
            return;
        row.ArtKey = key;
        CoverArtUi.Apply(row.Art, row.Initial, artPath, entry.DisplayName, CoverArtUi.Profile.ListThumb);
    }

    private void SetPreviewLoading(bool on)
    {
        _previewLoading = on;
        if (on)
        {
            _previewInitial.Hide();
            _previewLoad.Show();
            _previewSpinner.Step();
            _previewSpinner.Root.Show();
            _previewSpinner.Root.Raise();
            _previewLoad.Raise();
        }
        else
        {
            _previewLoad.Hide();
            _previewSpinner.Root.Hide();
            if (!CoverArtUi.Ready(_previewArt))
                _previewInitial.Show();
        }
    }

    private void ResetPreview()
    {
        _previewShownPath = null; _lastPreviewKey = ""; _previewDeadline = 0; _coverStatus = "";
        SetPreviewLoading(false); CoverArtUi.Clear(_previewArt);
    }

    private void UpdatePreview()
    {
        if (!_visible || _page != PageGames) return;
        var g = SelectedGame;
        if (g == null || !LibraryUiStore.CoverArtEnabled)
        {
            ResetPreview(); _previewInitial.Text = g == null ? "" : CoverArtUi.InitialLetter(g.Value.DisplayName);
            _previewInitial.Show(); return;
        }
        var jewel = LibraryUiStore.CoverLayout == CoverArtLayout.JewelCase;
        string? artPath;
        if (jewel)
            artPath = NetCoverCache.ResolveJewel(g.Value);
        else if (LibraryUiStore.CoverLayout == CoverArtLayout.Front)
            artPath = NetCoverCache.ResolveCached(g.Value, NetCoverCache.Tier.Preview)
                ?? NetCoverCache.ResolveCached(g.Value, NetCoverCache.Tier.Thumb);
        else
            artPath = NetCoverCache.ResolveDisc(g.Value);
        artPath ??= NetCoverCache.ResolveCached(g.Value, NetCoverCache.Tier.Preview);
        if (artPath == null && NetCoverCache.HasBoxCache(g.Value))
        {
            artPath = NetCoverCache.ResolveCached(g.Value, NetCoverCache.Tier.Thumb)
                ?? NetCoverCache.ResolveCached(g.Value, NetCoverCache.Tier.Preview);
        }

        var stamp = artPath == null ? 0L : File.GetLastWriteTimeUtc(artPath).Ticks;
        var key = g.Value.Path + "|" + artPath + "|" + LibraryUiStore.CoverLayout + "|" + stamp;
        if (key == _lastPreviewKey) return;
        ResetPreview();
        _lastPreviewKey = key;

        if (artPath == null && NetCoverCache.HasBoxCache(g.Value))
        {
            _previewShownPath = null;
            SetPreviewLoading(true);
            _previewDeadline = Environment.TickCount64 + 8000;
            var path = g.Value.Path;
            new Thread(() =>
            {
                try
                {
                    if (jewel)
                        NetCoverCache.EnsureJewelRaster(path);
                    else
                        NetCoverCache.EnsureDiscRaster(path);
                }
                catch (Exception ex)
                {
                    HostDiag.Fail("cover-variant", ex);
                }

                ElmSharp.EcoreMainloop.PostAndWakeUp(UpdatePreview);
            })
            { IsBackground = true, Name = "cover-variant" }.Start();
            _prefetchAt = Environment.TickCount64 + 350;
            return;
        }

        _previewShownPath = artPath;
        if (artPath != null)
        {
            _previewDeadline = Environment.TickCount64 + 6000;
            SetPreviewLoading(true);
        }

        CoverArtUi.Apply(
            _previewArt,
            _previewInitial,
            artPath,
            g.Value.DisplayName,
            CoverArtUi.Profile.Preview,
            ok =>
            {
                SetPreviewLoading(false);
                _previewDeadline = 0;
                if (ok)
                {
                    LayoutIfKnown();
                    _previewArt.Show();
                    _previewInitial.Hide();
                }
                else if (artPath != null)
                    HostDiag.Note("cover bind fail: " + artPath);
                RefreshPreviewMatVisibility();
            });
        _prefetchAt = Environment.TickCount64 + 350;
    }

    private void SetHeroMetaVisible(bool show)
    {
        if (show)
        {
            _heroFacts.Show();
            _heroBlurb.Show();
        }
        else
        {
            _heroFacts.Hide();
            _heroBlurb.Hide();
            foreach (var shot in _heroShots)
                shot.Hide();
        }
    }

    private void LayoutHeroCatalogPanel(bool cinematic, int w, int h, int listW, int margin)
    {
        if (!cinematic)
            return;
        var metaX = listW + margin * 2;
        var metaW = Math.Max(160, w - listW - margin * 3);
        var y = (int)_heroHint.PositionY + _heroHint.HeightSpecification + 6;
        var bottom = (int)(h - FooterH) - 8;
        var remain = Math.Max(60, bottom - y);
        var factsH = Math.Min(130, remain / 3);
        var blurbH = Math.Min(110, remain / 3);
        const int shotH = 76;
        _heroFacts.PositionX = metaX;
        _heroFacts.PositionY = y;
        _heroFacts.WidthSpecification = metaW;
        _heroFacts.HeightSpecification = factsH;
        y += factsH + 4;
        _heroBlurb.PositionX = metaX;
        _heroBlurb.PositionY = y;
        _heroBlurb.WidthSpecification = metaW;
        _heroBlurb.HeightSpecification = blurbH;
        y += blurbH + 8;
        var gap = 8;
        var shotW = Math.Max(80, (metaW - gap * 2) / 3);
        for (var i = 0; i < _heroShots.Length; i++)
        {
            var shot = _heroShots[i];
            shot.PositionX = metaX + i * (shotW + gap);
            shot.PositionY = y;
            shot.WidthSpecification = shotW;
            shot.HeightSpecification = shotH;
        }
    }

    private void UpdateHero()
    {
        var g = SelectedGame;
        if (g == null)
        {
            _heroTitle.Text = UiStrings.PickGame;
            _heroHint.Text = "";
            _heroFacts.Text = "";
            _heroBlurb.Text = "";
            UpdateHeroScreenshots(PsxCatalogMeta.None);
            return;
        }

        var catalog = PsxCatalogClient.Resolve(g.Value);
        _heroTitle.Text = catalog.DisplayTitle(FriendlyName(g.Value.DisplayName));
        _title.Text = UiStrings.GamesCount(_games.Count) + $"   ·   {_selected + 1}/{_games.Count}";
        if (CinematicLibrary)
        {
            _heroFacts.Text = PsxCatalogText.FormatFacts(catalog);
            _heroBlurb.Text = PsxCatalogText.FormatBlurb(catalog);
            UpdateHeroScreenshots(catalog);
            SetHeroMetaVisible(true);
        }
        else
        {
            _heroFacts.Text = "";
            _heroBlurb.Text = "";
            SetHeroMetaVisible(false);
        }

        RefreshCoverStatus();
        if (!CinematicLibrary)
        {
            var path = ShortPath(g.Value.Path);
            var extra = catalog.IsEmpty ? "" : "\n" + PsxCatalogText.FormatFacts(catalog);
            _heroHint.Text = path + extra + "\n" + UiStrings.HeroHintPlay;
        }

        PrefetchSelectedCatalog();
    }

    private void UpdateHeroScreenshots(PsxCatalogMeta catalog)
    {
        // NUI na TV: sem ResourceUrl http(s) — só ficheiros locais (ver CoverArtUi).
        for (var i = 0; i < _heroShots.Length; i++)
        {
            var shot = _heroShots[i];
            shot.Hide();
            shot.ResourceUrl = "";
        }
        _ = catalog;
    }

    private void PrefetchSelectedCatalog()
    {
        var g = SelectedGame;
        if (g == null)
            return;
        var cat = PsxCatalogClient.Resolve(g.Value);
        if (cat.HasRichDetail)
            return;
        PsxCatalogClient.Prefetch(g.Value, () =>
        {
            if (!_visible || _page != PageGames)
                return;
            ElmSharp.EcoreMainloop.PostAndWakeUp(() =>
            {
                UpdateHero();
                LayoutIfKnown();
            });
        });
    }

    private void RefreshCoverStatus()
    {
        var game = SelectedGame;
        if (game == null) return;
        var source = game.Value.DisplayName.StartsWith("net ", StringComparison.OrdinalIgnoreCase) ? "REDE" :
            game.Value.DisplayName.StartsWith("usb ", StringComparison.OrdinalIgnoreCase) ? "USB" : "LOCAL";
        var catalog = PsxCatalogClient.Resolve(game.Value);
        var catalogNote = catalog.HasRichDetail ? "" : (string.IsNullOrEmpty(game.Value.Serial) ? "" : "   •   " + UiStrings.CatalogLoading);
        var cached = LibraryUiStore.CoverArtEnabled && game != null && NetCoverCache.HasDisplayableBoxCache(game.Value);
        var rendering = cached && !CoverArtUi.Ready(_previewArt) &&
                        (CoverArtPixmap.HasDisplayUrl(_previewArt) || _previewShownPath != null);
        var status = source + "   •   " + (!LibraryUiStore.CoverArtEnabled ? "Capas desligadas" :
            _previewLoading ? "Carregando capa" : CoverArtUi.Ready(_previewArt) ? "OK: jogar" :
            rendering ? "A renderizar capa" :
            cached ? "Capa em cache" :
            CoverPipeline.Busy ? "Buscando capas" : "Sem capa disponível") + catalogNote;
        if (_coverStatus == status) return;
        _coverStatus = status;
        if (CinematicLibrary)
            _heroHint.Text = status + "\n" + UiStrings.HeroHintPlay;
    }

    private void StackHeroLayers()
    {
        if (_backdropStacked)
            return;
        _heroBackdrop.Lower();
        _heroDim.Lower();
        _listScrim.Raise();
        _list.Raise();
        _previewPanel.Raise();
        _backdropStacked = true;
    }

    /// <summary>Fundo shell PCSX TV (<c>shared/res/retrotizen-shell-bg.png</c>).</summary>
    private void EnsureShellBackground()
    {
        if (!_visible)
        {
            _heroBackdrop.Hide();
            _heroDim.Hide();
            return;
        }

        try
        {
            ShellBackdrop.Ensure(_heroBackdrop, ref _libraryBgBoundPath, () =>
            {
                if (!_visible)
                    return;
                _heroDim.Show();
                StackHeroLayers();
            });
        }
        catch (Exception ex)
        {
            HostDiag.Fail("hero-backdrop", ex);
            _heroBackdrop.Hide();
            _heroDim.Hide();
        }
    }

    private void RefreshPreviewMatVisibility()
    {
        if (!CinematicLibrary)
        {
            if (!CoverArtUi.Ready(_previewArt))
                _previewMat.Show();
            return;
        }

        if (CoverArtUi.Ready(_previewArt) || CoverArtPixmap.HasDisplayUrl(_previewArt))
            _previewMat.Hide();
        else
            _previewMat.Show();
    }

    private void ResolveCoverLayoutPixels(out int coverW, out int coverH)
    {
        PreviewPanelSize(out coverW, out coverH);
        var path = SelectedPreviewAssetPath();
        if (TryReadPngSize(path, out var px, out var py))
        {
            coverW = px;
            coverH = py;
        }
    }

    private string? SelectedPreviewAssetPath()
    {
        if (!string.IsNullOrEmpty(_previewShownPath))
            return _previewShownPath;
        var g = SelectedGame;
        if (g == null || !LibraryUiStore.CoverArtEnabled)
            return null;
        var entry = g.Value;
        string? artPath;
        if (LibraryUiStore.CoverLayout == CoverArtLayout.JewelCase)
            artPath = NetCoverCache.ResolveJewel(entry);
        else if (LibraryUiStore.CoverLayout == CoverArtLayout.Front)
            artPath = NetCoverCache.ResolveCached(entry, NetCoverCache.Tier.Preview)
                ?? NetCoverCache.ResolveCached(entry, NetCoverCache.Tier.Thumb);
        else
            artPath = NetCoverCache.ResolveDisc(entry);
        artPath ??= NetCoverCache.ResolveCached(entry, NetCoverCache.Tier.Preview);
        if (artPath == null && NetCoverCache.HasBoxCache(entry))
        {
            artPath = NetCoverCache.ResolveCached(entry, NetCoverCache.Tier.Thumb)
                ?? NetCoverCache.ResolveCached(entry, NetCoverCache.Tier.Preview);
        }

        return artPath;
    }

    private static bool TryReadPngSize(string? path, out int width, out int height)
    {
        width = height = 0;
        if (string.IsNullOrEmpty(path) || !File.Exists(path))
            return false;
        try
        {
            var buf = new byte[24];
            using var f = File.OpenRead(path);
            if (f.Read(buf, 0, 24) < 24)
                return false;
            if (buf[0] != 0x89 || buf[1] != (byte)'P')
                return false;
            width = (buf[16] << 24) | (buf[17] << 16) | (buf[18] << 8) | buf[19];
            height = (buf[20] << 24) | (buf[21] << 16) | (buf[22] << 8) | buf[23];
            return width > 8 && height > 8;
        }
        catch
        {
            return false;
        }
    }

    private static void LayoutCoverSlot(
        View mat,
        ImageView art,
        TextLabel initial,
        int framePad,
        int frameW,
        int frameH,
        int coverW,
        int coverH)
    {
        var innerW = Math.Max(8, frameW - framePad * 2);
        var innerH = Math.Max(8, frameH - framePad * 2);
        var scale = Math.Min(innerW / (float)Math.Max(1, coverW), innerH / (float)Math.Max(1, coverH));
        var artW = Math.Min(innerW, Math.Max(8, (int)(coverW * scale)));
        var artH = Math.Min(innerH, Math.Max(8, (int)(coverH * scale)));
        var left = framePad + (innerW - artW) / 2;
        var top = framePad + (innerH - artH) / 2;
        mat.PositionX = left;
        mat.PositionY = top;
        mat.WidthSpecification = artW;
        mat.HeightSpecification = artH;
        PlaceCoverChild(art, left, top, artW, artH);
        PlaceCoverChild(initial, left, top, artW, artH);
    }

    private static void PlaceCoverChild(View child, int left, int top, int width, int height)
    {
        child.ParentOrigin = ParentOrigin.TopLeft;
        child.AnchorPoint = AnchorPoint.TopLeft;
        child.PositionX = left;
        child.PositionY = top;
        child.WidthSpecification = width;
        child.HeightSpecification = height;
        if (child is ImageView art)
            art.FittingMode = FittingModeType.ShrinkToFit;
    }

    private int WrapIndex(int index)
    {
        var n = _games.Count;
        if (n <= 0)
            return 0;
        index %= n;
        if (index < 0)
            index += n;
        return index;
    }

    private static string ShortPath(string path)
    {
        if (path.Length <= 88)
            return path;
        var file = System.IO.Path.GetFileName(path);
        var dir = System.IO.Path.GetDirectoryName(path);
        if (string.IsNullOrEmpty(dir))
            return file;
        var tail = dir.Length <= 40 ? dir : "..." + dir.Substring(dir.Length - 37);
        return tail + "/" + file;
    }

    private static string? CoverPath(GameEntry entry, NetCoverCache.Tier tier) =>
        NetCoverCache.Resolve(entry, tier);

    private void LayoutIfKnown()
    {
        var size = _lastSize.Width > 0 ? _lastSize : Window.Instance.WindowSize;
        if (size.Width > 0)
            Layout(size);
    }

    private static string FriendlyName(string displayName) => TvCollection.Title(displayName);

}
