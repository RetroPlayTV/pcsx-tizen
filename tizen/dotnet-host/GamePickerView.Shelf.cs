using System;
using System.Collections.Generic;
using System.Linq;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;

namespace PcsxTizenTv;

internal enum LibraryCommand { None, Play, Refresh, Exit }

internal sealed partial class GamePickerView
{
    private readonly View _shell = Fill();
    private readonly View _shelf = Fill();
    private readonly TvCollection _collection;
    private readonly List<Action<float>> _placements = new();
    private readonly List<TextLabel> _navigation = new();
    private readonly List<TextLabel> _alphabet = new();
    private readonly TextLabel _layoutToggle = Label(), _refresh = Label(), _position = Label();
    private readonly TextLabel _pageUp = Label(), _pageDown = Label();
    private readonly View _sourceIcon = new(), _usbIcon = new(), _localIcon = new();
    private readonly ImageView _networkIcon = new() { FittingMode = FittingModeType.ShrinkToFit };
    private readonly List<TextLabel> _keys = new();
    private readonly View _keyboard = new() { BackgroundColor = UiTheme.Panel };
    private readonly View _underline = new() { BackgroundColor = UiTheme.Cyan };
    private readonly TextLabel _search = Label();
    private readonly TextLabel _clock = Label();
    private readonly TextLabel _name = Label();
    private readonly TextLabel _information = Label();
    private readonly TextLabel _guide = Label();
    private readonly TextLabel _message = Label();
    private const int ListRows = TvNavigation.ListRows;
    private const int GridSize = TvNavigation.GridSize;
    private const int GridTop = 182, TileSize = 202, CoverInset = 5;
    private const int CoverSize = TileSize - 2 * CoverInset;
    private const int GridPitch = TileSize + 14, ColumnPitch = TileSize + 16;
    private const int GridLeft = (1920 - (TvNavigation.GridColumns - 1) * ColumnPitch - TileSize) / 2;
    private int _gridStart;
    private (int[]? indices, int first, int size) _coverWindow;
    private long _listCoverAt;
    private static int ShelfSize => LibraryUiStore.ListView ? ListRows : GridSize;
    private readonly List<(TextLabel Row, TextLabel Favorite)> _shelfRows = new();
    private readonly List<Tile> _tiles = new();
    private bool _searching, _confirmExit;
    private int _zone = 2, _column, _key;
    private string _draft = "";
    private long _noticeUntil, _clockAt;
    private float _unit = 1;
    private bool OnShelf => _page == PageGames;
    private static string Pick(string pt, string en, string es) => UiLocale.Pick(pt, en, es);
    private static View Fill() => new()
    {
        WidthResizePolicy = ResizePolicyType.FillToParent,
        HeightResizePolicy = ResizePolicyType.FillToParent,
        BackgroundColor = Color.Transparent
    };
    private static TextLabel Label() => new()
    {
        TextColor = UiTheme.TextPrimary, Ellipsis = true,
        VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center
    };

    private sealed class Tile
    {
        internal readonly View Frame = new();
        internal readonly TextLabel Placeholder = Label();
        internal readonly ImageView Cover = new() { FittingMode = FittingModeType.ShrinkToFit };
        internal readonly TextLabel Badge = Label();
        internal string? Key;
        internal void Clear()
        {
            Key = null;
            CoverArtUi.Clear(Cover);
            Frame.Hide();
        }
    }

    private void Place(View parent, View view, int x, int y, int w, int h, int pixels = 0, int radius = 0)
    {
        view.PivotPoint = PivotPoint.TopLeft;
        view.PositionUsesPivotPoint = true;
        view.ParentOrigin = ParentOrigin.TopLeft;
        view.WidthResizePolicy = view.HeightResizePolicy = ResizePolicyType.Fixed;
        parent.Add(view);
        _placements.Add(scale =>
        {
            view.Position = new Position((int)(x * scale), (int)(y * scale));
            view.WidthSpecification = Math.Max(1, (int)(w * scale));
            view.HeightSpecification = Math.Max(1, (int)(h * scale));
            if (view is TextLabel text) text.PixelSize = pixels * scale;
            if (radius > 0) view.CornerRadius = radius * scale;
        });
    }

    private void BuildShelf()
    {
        _shell.Add(_root);
        _shell.Add(_shelf);
        var brand = new ImageView { FittingMode = FittingModeType.ShrinkToFit };
        var fallback = Label();
        fallback.Text = HostEdition.ProductName;
        Place(_shelf, fallback, 96, 17, 258, 64, 36);
        Place(_shelf, brand, 96, 22, 258, 54);
        var logoPath = LibraryAssets.BrandPath();
        if (logoPath != null)
        {
            var pixels = CoverArtPixmap.DecodeRgba(logoPath, out var width, out var height);
            if (pixels != null && CoverArtPixmap.Bind(brand, logoPath, pixels, width, height))
                CoverArtPixmap.PresentIfBound(brand, fallback);
        }
        var starts = new[] { 376, 609, 821, 1040, 1350, 1530 };
        var widths = new[] { 220, 198, 205, 296, 118, 154 };
        for (int i = 0; i < starts.Length; i++)
        {
            var tab = Label();
            Place(_shelf, tab, starts[i], 16, widths[i], 64, 29, 14);
            _navigation.Add(tab);
        }
        Place(_shelf, _clock, 1690, 14, 139, 68, 34);
        Place(_shelf, _underline, 410, 87, 152, 5);
        Place(_shelf, new View { BackgroundColor = UiTheme.Line }, 96, 98, 1728, 2);
        for (int i = 0; i < TvCollection.Alphabet.Length; i++)
        {
            var letter = Label();
            letter.Text = TvCollection.Alphabet[i].ToString();
            Place(_shelf, letter, 96 + i * 51, 112, 48, 52, 26, 10);
            _alphabet.Add(letter);
        }
        _pageUp.Text = "↑";
        _pageDown.Text = "↓";
        Place(_shelf, _pageUp, 1544, 111, 56, 54, 30, 12);
        Place(_shelf, _position, 1604, 111, 160, 54, 25);
        Place(_shelf, _pageDown, 1768, 111, 56, 54, 30, 12);
        for (var i = 0; i < GridSize; i++)
        {
            var tile = new Tile();
            int column = i % TvNavigation.GridColumns;
            int row = i / TvNavigation.GridColumns;
            Place(_shelf, tile.Frame, GridLeft + ColumnPitch * column, GridTop + GridPitch * row, TileSize, TileSize, radius: 16);
            Place(tile.Frame, tile.Placeholder, 10, 10, TileSize - 20, TileSize - 20, 23);
            tile.Placeholder.MultiLine = true;
            // Older caches contain PS1 fronts stretched to a portrait box.
            tile.Cover.FittingMode = FittingModeType.Fill;
            Place(tile.Frame, tile.Cover, CoverInset, CoverInset, CoverSize, CoverSize, radius: 12);
            Place(tile.Frame, tile.Badge, TileSize - 56, 12, 44, 44, 27, 22);
            tile.Badge.BackgroundColor = UiTheme.Bg;
            tile.Badge.TextColor = UiTheme.FavoriteStar;
            tile.Badge.Text = "★";
            _tiles.Add(tile);
        }
        // The last tile is the single preview shared by all list rows.
        var preview = new Tile();
        Place(_shelf, preview.Frame, 1220, GridTop + 8, 458, 458, radius: 20);
        Place(preview.Frame, preview.Placeholder, 24, 24, 410, 410, 34);
        preview.Placeholder.MultiLine = true;
        Place(preview.Frame, preview.Cover, 9, 9, 440, 440, radius: 12);
        _tiles.Add(preview);
        for (int i = 0; i < ListRows; i++)
        {
            // Give the single line its full height. NUI can reduce a tightly
            // fitting nested label to just the ellipsis at TV font scales.
            var row = Label();
            row.HorizontalAlignment = HorizontalAlignment.Begin;
            row.MultiLine = false;
            row.Ellipsis = false;
            Place(_shelf, row, 96, GridTop + 36 * i, 980, 36, 23, 7);
            _placements.Add(scale => row.Padding = new Extents((ushort)(18 * scale), (ushort)(54 * scale), 0, 0));
            var favorite = Label();
            favorite.Text = "★";
            favorite.TextColor = UiTheme.FavoriteStar;
            Place(row, favorite, 930, 0, 44, 36, 23);
            _shelfRows.Add((row, favorite));
        }
        // Fixed-height DALi labels may collapse to "..." when the font line
        // metrics exceed the box, even for a short string.
        foreach (var label in new[] { _name, _information, _guide, _message, _layoutToggle, _refresh,
                                      _pageUp, _position, _pageDown })
            label.Ellipsis = false;
        _name.MultiLine = true;
        _guide.MultiLine = true;
        _information.TextColor = UiTheme.TextMuted;
        Place(_shelf, _name, 96, 820, 1300, 88, 30);
        Place(_shelf, _information, 96, 906, 1300, 42, 22);
        Place(_shelf, _layoutToggle, 1430, 835, 176, 62, 25, 14);
        Place(_shelf, _refresh, 1620, 835, 204, 62, 25, 14);
        Place(_shelf, new View { BackgroundColor = UiTheme.Line }, 96, 950, 1728, 2);
        Place(_shelf, _guide, 96, 958, 1728, 90, 24);
        Place(_shelf, _message, 96, 906, 1728, 42, 22, 12);
        BuildSourceIcons();
        _placements.Add(LayoutShelfDetails);
        Place(_shelf, _keyboard, 418, 192, 1084, 696, radius: 32);
        Place(_keyboard, _search, 40, 24, 1004, 100, 36);
        const string letters = "ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789";
        for (var i = 0; i < 40; i++)
        {
            var key = Label();
            if (i < letters.Length)
            {
                key.Text = letters[i].ToString();
                Place(_keyboard, key, 46 + (i % 9) * 111, 141 + i / 9 * 101, 99, 88, 32, 13);
            }
            else Place(_keyboard, key, 46 + (i - 36) * 250, 556, 238, 92, 27, 13);
            _keys.Add(key);
        }
        _keyboard.Hide();
        _shelf.Hide();
    }

    private void BuildSourceIcons()
    {
        Place(_shelf, _sourceIcon, 96, 844, 40, 38);
        foreach (var icon in new View[] { _networkIcon, _usbIcon, _localIcon })
            Place(_sourceIcon, icon, 0, 0, 40, 38);
        if (LibraryAssets.WifiPath() is string path)
        {
            var pixels = CoverArtPixmap.DecodeRgba(path, out var width, out var height);
            if (pixels != null && CoverArtPixmap.Bind(_networkIcon, path, pixels, width, height))
                CoverArtPixmap.PresentIfBound(_networkIcon, null);
        }
        void Bar(View parent, int x, int y, int w, int h, bool cutout = false) =>
            Place(parent, new View { BackgroundColor = cutout ? UiTheme.Bg : UiTheme.Cyan }, x, y, w, h, radius: 2);
        Bar(_usbIcon, 12, 1, 16, 14);
        Bar(_usbIcon, 15, 5, 3, 5, true);
        Bar(_usbIcon, 22, 5, 3, 5, true);
        Bar(_usbIcon, 8, 15, 24, 22);
        Bar(_localIcon, 2, 6, 36, 26);
        Bar(_localIcon, 5, 9, 30, 13, true);
        Bar(_localIcon, 28, 25, 5, 4, true);
    }

    private bool _detailsList, _detailsCover;

    private void LayoutShelfDetails(float scale)
    {
        bool list = _detailsList = LibraryUiStore.ListView;
        _detailsCover = LibraryUiStore.CoverArtEnabled;
        int offset = list && !_detailsCover ? -200 : 0;
        void Box(TextLabel label, int x, int y, int width, int height, int font)
        {
            label.Position = new Position((int)(x * scale), (int)((y + offset) * scale));
            label.WidthSpecification = (int)(width * scale);
            label.HeightSpecification = (int)(height * scale);
            label.PixelSize = font * scale;
        }
        _name.HorizontalAlignment = _information.HorizontalAlignment =
            list ? HorizontalAlignment.Center : HorizontalAlignment.Begin;
        _sourceIcon.Position = new Position((int)((list ? 1096 : 96) * scale),
            (int)(((list ? 689 : 844) + offset) * scale));
        Box(_name, list ? 1150 : 152, list ? 656 : 820, list ? 654 : 1244, list ? 104 : 86, list ? 26 : 30);
        Box(_information, list ? 1080 : 152, list ? 760 : 906, list ? 738 : 1244, 42, 22);
        Box(_layoutToggle, list ? 1252 : 1430, list ? 820 : 835, 176, 62, 25);
        Box(_refresh, list ? 1442 : 1620, list ? 820 : 835, 204, 62, 25);
    }

    private void LayoutShelf(int w, int h)
    {
        _unit = Math.Min(w / 1920f, h / 1080f);
        _shelf.Position = new Position((int)((w - 1920 * _unit) / 2), (int)((h - 1080 * _unit) / 2));
        foreach (var place in _placements) place(_unit);
        PaintShelf();
    }

    private void Highlight(TextLabel item, bool focus)
    {
        item.BackgroundColor = focus ? UiTheme.RowSelected : Color.Transparent;
        item.TextColor = focus ? UiTheme.Ice : UiTheme.TextMuted;
        item.BorderlineWidth = focus ? 5 * _unit : 0;
        item.BorderlineColor = UiTheme.FocusBorder;
    }

    private bool _refreshing;
    internal void SetRefreshing(bool value)
    {
        _refreshing = value;
        if (OnShelf && _visible) PaintShelf();
    }

    private void PaintShelf()
    {
        if (!OnShelf) { _shelf.Hide(); return; }
        if (_detailsList != LibraryUiStore.ListView || _detailsCover != LibraryUiStore.CoverArtEnabled)
            LayoutShelfDetails(_unit);
        _shelf.Show();
        _shelf.Raise();
        var c = _collection;
        _selected = Math.Max(0, c.Index);
        var titles = new[] { Pick("Biblioteca","Library","Biblioteca"), Pick("Recentes","Recent","Recientes"),
            Pick("Favoritos","Favorites","Favoritos"), Pick("Configurações","Settings","Ajustes"),
            _confirmExit ? "OK?" : Pick("Sair","Exit","Salir"), Pick("Buscar","Search","Buscar") };
        for (var i = 0; i < titles.Length; i++)
        {
            _navigation[i].Text = titles[i];
            Highlight(_navigation[i], !_searching && _zone == 0 && _column == i);
        }
        _navigation[c.Tab].TextColor = UiTheme.Ice;
        _underline.PositionX = (new[] { 410, 632, 847 })[c.Tab] * _unit;
        _clock.Text = DateTime.Now.ToString("HH:mm");
        var count = c.Indices.Length;
        if (count == 0 && _zone is 1 or 2) { _zone = 3; _column = 0; }
        if (_zone == 1 && !c.CanFocus(_column, ShelfSize)) _column = c.CurrentLetter;
        var page = c.Cursor / ShelfSize;
        _gridStart = TvNavigation.GridStart(_gridStart, c.Cursor, count);
        var window = (c.Indices, LibraryUiStore.ListView ? page * ShelfSize : _gridStart, ShelfSize);
        if (window != _coverWindow)
        {
            _coverWindow = window;
            CoverArtDownloader.ChangeWindow();
            _prefetchAt = Environment.TickCount64 + 350;
        }
        _layoutToggle.Text = LibraryUiStore.ListView ? Pick("Mosaico","Grid","Mosaico") : Pick("Lista","List","Lista");
        _refresh.Text = _refreshing ? Pick("Lendo…","Loading…","Leyendo…") : Pick("Atualizar","Refresh","Actualizar");
        var pages = (count + ShelfSize - 1) / ShelfSize;
        _position.Text = $"{(pages == 0 ? 0 : page + 1)} / {pages}";
        Highlight(_layoutToggle, _zone == 3 && _column == 0);
        Highlight(_refresh, _zone == 3 && _column == 1);
        if (_zone != 3 || _column != 0) _layoutToggle.BackgroundColor = UiTheme.Panel;
        if (_zone != 3 || _column != 1) _refresh.BackgroundColor = UiTheme.Panel;
        Highlight(_pageUp, _zone == 1 && _column == TvCollection.PreviousPage);
        Highlight(_pageDown, _zone == 1 && _column == TvCollection.NextPage);
        if (pages <= 1) _pageUp.TextColor = _pageDown.TextColor = UiTheme.TextDim;
        for (var i = 0; i < _alphabet.Count; i++)
        {
            var item = _alphabet[i];
            var focus = _zone == 1 && _column == i;
            Highlight(item, focus);
            if (!c.HasLetter(i)) item.TextColor = UiTheme.TextDim;
            else if (!focus && i == c.CurrentLetter)
            {
                item.BackgroundColor = UiTheme.AccentSoft;
                item.TextColor = UiTheme.Cyan;
            }
        }
        for (int i = 0; i < ListRows; i++)
        {
            var (row, favorite) = _shelfRows[i];
            int pos = page * ShelfSize + i;
            if (!LibraryUiStore.ListView || pos >= count) { row.Hide(); continue; }
            int index = c.Indices[pos];
            var game = _games[index];
            row.Text = $"{pos + 1:D2}    {FriendlyName(game.DisplayName)}";
            if (c.Favorite(index)) favorite.Show(); else favorite.Hide();
            bool current = pos == c.Cursor;
            row.BackgroundColor = current ? UiTheme.RowSelected : UiTheme.Panel;
            row.BorderlineColor = UiTheme.FocusBorder;
            row.BorderlineWidth = current && _zone == 2 ? 3 * _unit : 0;
            row.Show();
        }
        for (var i = 0; i < _tiles.Count; i++)
        {
            bool preview = i == GridSize;
            var pos = preview ? c.Cursor : _gridStart + i;
            // Reuse the bound textures that stay visible after a one-row scroll.
            var tile = _tiles[preview ? GridSize : pos % GridSize];
            if (!preview && !LibraryUiStore.ListView)
                tile.Frame.PositionY = (int)((GridTop + GridPitch * (i / TvNavigation.GridColumns)) * _unit);
            if (preview != LibraryUiStore.ListView || pos >= count || (preview && !LibraryUiStore.CoverArtEnabled))
            {
                if (tile.Key != null) tile.Clear();
                else tile.Frame.Hide();
                continue;
            }
            var index = c.Indices[pos];
            var game = _games[index];
            var focused = !preview && pos == c.Cursor && _zone == 2;
            tile.Frame.BackgroundColor = UiTheme.Panel;
            tile.Frame.BorderlineColor = UiTheme.FocusBorder;
            tile.Frame.BorderlineWidth = focused ? 6 * _unit : 0;
            tile.Frame.Show();
            if (!preview)
            {
                if (c.Favorite(index)) { tile.Badge.Show(); tile.Badge.Raise(); } else tile.Badge.Hide();
            }
            if (preview && _listCoverAt != 0) { tile.Placeholder.Hide(); continue; }
            if (!_visible) continue;
            var path = !LibraryUiStore.CoverArtEnabled ? null :
                CoverPath(game, NetCoverCache.Tier.Preview) ?? CoverPath(game, NetCoverCache.Tier.Thumb);
            var key = game.Path + "|" + path;
            if (key == tile.Key) continue;
            tile.Key = key;
            CoverArtUi.Apply(tile.Cover, tile.Placeholder, path, game.DisplayName, CoverArtUi.Profile.Shelf, ok => { if (ok && !preview) tile.Badge.Raise(); }, CoverArtRaster.PreviewH);
            tile.Placeholder.Text = FriendlyName(game.DisplayName);
        }
        _networkIcon.Hide();
        _usbIcon.Hide();
        _localIcon.Hide();
        if (c.Selected is GameEntry selected)
        {
            _name.Text = FriendlyName(selected.DisplayName);
            var source = RomNetMaterializer.IsNetworkPath(selected.Path) ? _networkIcon :
                selected.DisplayName.StartsWith("usb ", StringComparison.OrdinalIgnoreCase) ? _usbIcon : _localIcon;
            source.Show();
            _information.Text = string.Join("   •   ", new[] { $"{c.Cursor + 1} / {count}", selected.Serial,
                c.Query.Length > 0 ? "“" + c.Query + "”" : null }.Where(t => !string.IsNullOrWhiteSpace(t)));
        }
        else
        {
            _name.Text = Pick("Nenhum jogo","No games","Sin juegos");
            _information.Text = _games.Count == 0 ? EmptyLibraryText() : Pick("Voltar para ver todos","Back to all games","Volver a todos");
        }
        if (_noticeUntil > Environment.TickCount64 && !LibraryUiStore.ListView) _information.Hide();
        else _information.Show();
        _guide.Text = _confirmExit
            ? Pick("Sair do aplicativo?", "Exit the app?", "¿Salir de la aplicación?") +
                $"     {UiStrings.ConfirmKey}     {UiStrings.CancelKey}"
            : GamesGuide();
        if (_searching) PaintKeyboard(); else _keyboard.Hide();
    }

    private string FavoriteLabel => _collection.Index >= 0 && _collection.Favorite(_collection.Index)
        ? Pick("Tirar dos favoritos", "Unfavorite", "Quitar de favoritos")
        : Pick("Favoritar", "Favorite", "Añadir a favoritos");

    private bool _modifierHeld;

    internal void ShowModifierGuide(bool held)
    {
        if (_modifierHeld == held) return;
        _modifierHeld = held;
        if (CanPageGames) _guide.Text = GamesGuide();
    }

    private string GamesGuide()
    {
        if (CanPageGames && _modifierHeld)
            return Pick("Select + X/□ Perfil global    Select + LB/L1 Filtro    Select + RB/R1 Origem dos jogos",
                        "Select + X/□ Global preset    Select + LB/L1 Filter    Select + RB/R1 Game source",
                        "Select + X/□ Perfil global    Select + LB/L1 Filtro    Select + RB/R1 Origen de juegos");
        if (_searching)
            return Pick("↑↓←→ Teclas    A/×/OK Digitar    X/□ Apagar    Y/△ Espaço    Start Buscar",
                        "↑↓←→ Keys    A/×/OK Type    X/□ Delete    Y/△ Space    Start Search",
                        "↑↓←→ Teclas    A/×/OK Escribir    X/□ Borrar    Y/△ Espacio    Start Buscar") +
                "    " + UiStrings.CancelKey;
        if (_zone == 2 && CanPageGames)
            return Pick("↑↓←→ Navegar    A/×/OK Jogar    X/□ Opções    Y/△ ",
                        "↑↓←→ Navigate    A/×/OK Play    X/□ Settings    Y/△ ",
                        "↑↓←→ Navegar    A/×/OK Jugar    X/□ Ajustes    Y/△ ") + FavoriteLabel +
                Pick("    B/○ Ações\nLB/RB · L1/R1 · CH± Página    LT/RT · L2/R2 Letra    ",
                     "    B/○ Actions\nLB/RB · L1/R1 · CH± Page    LT/RT · L2/R2 Letter    ",
                     "    B/○ Acciones\nLB/RB · L1/R1 · CH± Página    LT/RT · L2/R2 Letra    ") + UiStrings.PauseShortcut;
        var movement = _zone switch
        {
            0 when _collection.Index < 0 => Pick("←→ Abas    ↓ Ações", "←→ Tabs    ↓ Actions", "←→ Pestañas    ↓ Acciones"),
            0 => Pick("←→ Abas    ↓ A–Z", "←→ Tabs    ↓ A–Z", "←→ Pestañas    ↓ A–Z"),
            1 => Pick("←→ Letra ou página    ↑ Abas    ↓ Jogos", "←→ Letter or page    ↑ Tabs    ↓ Games",
                      "←→ Letra o página    ↑ Pestañas    ↓ Juegos"),
            _ => Pick("←→ Ações    ↑ Abas", "←→ Actions    ↑ Tabs", "←→ Acciones    ↑ Pestañas") +
                 (_collection.Index < 0 ? "" : Pick("    ↓ Jogos", "    ↓ Games", "    ↓ Juegos")),
        };
        var back = _collection.Query.Length > 0 ? Pick("Limpar busca", "Clear search", "Borrar búsqueda")
            : _collection.Tab != 0 ? _navigation[0].Text
            : _collection.Index < 0 ? _navigation[4].Text : UiStrings.Back;
        return $"{movement}     {UiStrings.ConfirmKey}     {UiStrings.BackKey} {back}";
    }

    internal void OpenShelfGameSettings()
    {
        if (!CanPageGames || _collection.Selected is not GameEntry game) return;
        ShowPage(PageVideo);
        GameVideoProfileStore.OpenEditor(game);
        _fromShelfEditor = true;
        _gameVideoEditor = true;
        _optionRow = 0;
        PaintChrome();
    }

    internal void ToggleShelfFavorite()
    {
        if (!CanPageGames) return;
        bool removing = _collection.Favorite(_collection.Index);
        bool saved = _collection.Toggle();
        FocusGames(keepRows: true);
        Notify(!saved ? Pick("Favoritos só nesta sessão", "Favorites saved for this session only", "Favoritos solo en esta sesión") :
            removing ? Pick("Removido dos favoritos", "Removed from favorites", "Eliminado de favoritos") :
                       Pick("Adicionado aos favoritos", "Added to favorites", "Añadido a favoritos"));
    }

    private void PaintKeyboard()
    {
        _keyboard.Show();
        _keyboard.Raise();
        _search.Text = _draft.Length == 0 ? _navigation[5].Text : _draft;
        _keys[36].Text = Pick("Espaço","Space","Espacio");
        _keys[37].Text = Pick("Apagar","Delete","Borrar");
        _keys[38].Text = Pick("Limpar","Clear","Limpiar");
        _keys[39].Text = "OK";
        for (var i = 0; i < _keys.Count; i++) Highlight(_keys[i], _key == i);
    }

    internal bool CanPageGames => OnShelf && !_searching && !_aboutOpen && !_confirmExit && _zone == 2 && _collection.Index >= 0;

    internal void FocusAlphabet()
    {
        if (CanPageGames) FocusShelfStrip(_collection.CurrentLetter);
    }

    private void FocusActions()
    {
        _zone = 3;
        _column = 0;
        PaintShelf();
    }

    private void FocusShelfStrip(int column)
    {
        _zone = 1;
        _column = column;
        PaintShelf();
    }

    internal void StepGameLetter(int direction)
    {
        if (!CanPageGames) return;
        var c = _collection;
        var letter = c.NextLetter(c.CurrentLetter, direction);
        if (letter == c.CurrentLetter) return;
        c.JumpToLetter(letter);
        _listCoverAt = 0;
        FocusGames();
    }

    internal void StepGamePage(int direction)
    {
        if (!CanPageGames) return;
        int cursor = _collection.Cursor;
        int target = TvNavigation.Page(cursor, direction, _collection.Indices.Length, ShelfSize);
        if (!LibraryUiStore.ListView && target != cursor) _gridStart = target / GridSize * GridSize;
        MoveToGame(target);
    }

    private void MoveToGame(int target)
    {
        if (target == _collection.Cursor) return;
        _collection.Move(target - _collection.Cursor);
        if (LibraryUiStore.ListView)
        {
            _tiles[GridSize].Clear();
            _listCoverAt = Environment.TickCount64 + 150;
        }
        _prefetchAt = Environment.TickCount64 + 350;
        PaintShelf();
    }

    private void ShelfMove(int dx, int dy)
    {
        _confirmExit = false;
        if (_searching)
        {
            _key = TvNavigation.KeyboardStep(_key, dx, dy);
            PaintKeyboard();
            return;
        }
        if (dy != 0)
        {
            if (_zone == 2)
            {
                int target = LibraryUiStore.ListView
                    ? TvNavigation.ListVertical(_collection.Cursor, dy, _collection.Indices.Length)
                    : TvNavigation.GridVertical(_collection.Cursor, dy, _collection.Indices.Length);
                if (target >= 0) { MoveToGame(target); return; }
            }
            if (_zone == 3)
            {
                if (dy > 0 && _collection.Index < 0) return;
                _zone = dy < 0 ? 0 : 2;
            }
            else if (_zone == 0 && dy > 0 && _collection.Index < 0) _zone = 3;
            else _zone = Math.Clamp(_zone + dy, 0, 3);
            _column = _zone == 0 ? _collection.Tab :
                _zone == 1 ? _collection.CurrentLetter : 0;
        }
        else if (_zone == 2)
        {
            var cursor = _collection.Cursor;
            var count = _collection.Indices.Length;
            switch (TvNavigation.ShelfHorizontal(LibraryUiStore.ListView, cursor, dx, count))
            {
                case TvNavigation.HorizontalTarget.Layout:
                    FocusActions();
                    break;
                case TvNavigation.HorizontalTarget.Alphabet:
                    FocusAlphabet();
                    break;
                default:
                    MoveToGame(TvNavigation.GridHorizontal(cursor, dx, count));
                    break;
            }
            return;
        }
        else if (_zone == 1) _column = _collection.StepStrip(_column, dx, ShelfSize);
        else if (_zone == 3)
        {
            int next = _column + dx;
            if (next is >= 0 and <= 1) _column = next;
            else if (_collection.Indices.Length > ShelfSize)
            {
                FocusShelfStrip(next < 0 ? TvCollection.PreviousPage : TvCollection.NextPage);
                return;
            }
        }
        else _column = TvNavigation.Step(_column, dx, _navigation.Count);
        PaintShelf();
    }

    private void FocusGames(bool keepRows = false)
    {
        if (!keepRows) _gridStart = _collection.Cursor / GridSize * GridSize;
        _zone = _collection.Index < 0 ? 3 : 2;
        _column = 0;
        _prefetchAt = 0;
        PaintShelf();
    }

    internal void RequestExitConfirmation()
    {
        CompleteAnimationIfAny();
        _searching = false;
        _zone = 0;
        _column = 4;
        if (_page != PageGames) ShowPage(PageGames);
        _confirmExit = true;
        PaintChrome();
    }

    private bool ShelfBack()
    {
        if (_searching)
        {
            _searching = false;
            PaintShelf();
            return true;
        }
        if (_confirmExit) _confirmExit = false;
        else if (_zone == 2)
        {
            FocusActions();
            return true;
        }
        else if (_collection.Query.Length > 0) _collection.Search("");
        else if (_collection.Tab != 0) _collection.SelectTab(0);
        else if (_collection.Index < 0 && _zone == 3)
        {
            _zone = 0; _column = 4; _confirmExit = true; PaintShelf(); return true;
        }
        FocusGames(keepRows: true);
        return true;
    }

    internal bool Searching => OnShelf && _searching;

    internal void PressSearchKey(int key)
    {
        if (!Searching) return;
        if (key == 39)
        {
            _collection.Search(_draft.Trim());
            _searching = false;
            FocusGames();
        }
        else
        {
            if (key == 38) _draft = "";
            else if (key == 37) _draft = _draft.Length == 0 ? "" : _draft[..^1];
            else if (_draft.Length < 48) _draft += key == 36 ? " " : _keys[key].Text;
            PaintKeyboard();
        }
    }

    internal LibraryCommand ConfirmLibrary()
    {
        if (!OnShelf) return LibraryCommand.None;
        if (_searching)
        {
            PressSearchKey(_key);
            return LibraryCommand.None;
        }
        switch (_zone)
        {
            case 0:
                if (_column < 3) { _collection.SelectTab(_column); FocusGames(); }
                else if (_column == 3) ShowPage(PageVideo);
                else if (_column == 4)
                {
                    if (_confirmExit) return LibraryCommand.Exit;
                    _confirmExit = true;
                }
                else { _draft = _collection.Query; _key = 0; _searching = true; }
                break;
            case 1:
                if (_column is TvCollection.PreviousPage or TvCollection.NextPage)
                    _collection.TurnPage(_column == TvCollection.PreviousPage ? -1 : 1, ShelfSize);
                else
                    _collection.JumpToLetter(_column);
                _listCoverAt = 0;
                FocusGames();
                break;
            case 3:
                if (_column == 0)
                {
                    LibraryUiStore.ToggleView();
                    FocusGames();
                }
                else if (TvNavigation.Refresh(_zone, _column, _refreshing)) return LibraryCommand.Refresh;
                break;
            case 2:
                return CanPageGames ? LibraryCommand.Play : LibraryCommand.None;
        }
        PaintShelf();
        return LibraryCommand.None;
    }

    internal void RecordPlayed(GameEntry game)
    {
        if (!_collection.Played(game)) HostDiag.NoteOnce("recent-save", "Histórico disponível nesta sessão");
        _zone = 2;
    }
}
