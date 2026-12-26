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
    private readonly List<TextLabel> _tools = new();
    private readonly List<TextLabel> _keys = new();
    private readonly View _keyboard = new() { BackgroundColor = UiTheme.Panel };
    private readonly View _underline = new() { BackgroundColor = UiTheme.Cyan };
    private readonly TextLabel _search = Label();
    private readonly TextLabel _clock = Label();
    private readonly TextLabel _heading = Label();
    private readonly TextLabel _name = Label();
    private readonly TextLabel _information = Label();
    private readonly TextLabel _guide = Label();
    private readonly TextLabel _message = Label();
    private const int ListRows = TvNavigation.ListRows;
    private const int GridSize = TvNavigation.GridSize;
    private const int GridTop = 260, TileSize = 256, CoverInset = 6;
    private const int CoverSize = TileSize - 2 * CoverInset;
    private const int GridPitch = TileSize + 14, ColumnPitch = TileSize + 16;
    private const int GridLeft = (1920 - (TvNavigation.GridColumns - 1) * ColumnPitch - TileSize) / 2;
    private int _gridStart;
    private long _listCoverAt;
    private static int ShelfSize => LibraryUiStore.ListView ? ListRows : GridSize;
    private readonly List<(View Frame, TextLabel Title, TextLabel Favorite)> _shelfRows = new();
    private readonly List<Tile> _tiles = new();
    private bool _searching, _confirmExit;
    private int _lastTool, _zone = 2, _column, _key;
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

    private static readonly int[] toolX = new[] { 680, 896, 1112, 1328, 1616 };
    private static readonly int[] toolWidth = new[] { 200, 200, 200, 248, 208 };

    private void BuildShelf()
    {
        _shell.Add(_root);
        _shell.Add(_shelf);
        var brand = new ImageView { FittingMode = FittingModeType.ShrinkToFit };
        var fallback = Label();
        fallback.Text = HostEdition.ProductName;
        Place(_shelf, fallback, 96, 32, 258, 70, 38);
        Place(_shelf, brand, 96, 37, 258, 59);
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
            Place(_shelf, tab, starts[i], 29, widths[i], 76, 29, 14);
            _navigation.Add(tab);
        }
        Place(_shelf, _clock, 1690, 24, 139, 86, 34);
        Place(_shelf, _underline, 410, 111, 152, 5);
        Place(_shelf, new View { BackgroundColor = UiTheme.Line }, 96, 138, 1728, 2);
        _heading.HorizontalAlignment = HorizontalAlignment.Begin;
        Place(_shelf, _heading, 96, 172, 555, 74, 36);
        for (var i = 0; i < 5; i++)
        {
            var tool = Label();
            Place(_shelf, tool, toolX[i], 172, toolWidth[i], 74, 28, 16);
            _tools.Add(tool);
        }
        for (var i = 0; i < GridSize; i++)
        {
            var tile = new Tile();
            int column = i % TvNavigation.GridColumns;
            int row = i / TvNavigation.GridColumns;
            Place(_shelf, tile.Frame, GridLeft + ColumnPitch * column, GridTop + GridPitch * row, TileSize, TileSize, radius: 16);
            Place(tile.Frame, tile.Placeholder, 10, 10, TileSize - 20, TileSize - 20, 25);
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
        Place(_shelf, preview.Frame, 1220, GridTop, 458, 458, radius: 20);
        Place(preview.Frame, preview.Placeholder, 24, 24, 410, 410, 34);
        preview.Placeholder.MultiLine = true;
        Place(preview.Frame, preview.Cover, 9, 9, 440, 440, radius: 12);
        _tiles.Add(preview);
        for (int i = 0; i < ListRows; i++)
        {
            var frame = new View();
            Place(_shelf, frame, 96, GridTop + 40 * i, 950, 37, radius: 8);
            var title = Label();
            title.HorizontalAlignment = HorizontalAlignment.Begin;
            Place(frame, title, 20, 0, 870, 37, 27);
            var favorite = Label();
            favorite.Text = "★";
            favorite.TextColor = UiTheme.FavoriteStar;
            Place(frame, favorite, 894, 0, 48, 37, 27);
            _shelfRows.Add((frame, title, favorite));
        }
        _name.HorizontalAlignment = _information.HorizontalAlignment = HorizontalAlignment.Begin;
        Place(_shelf, _name, 96, 796, 961, 60, 44);
        Place(_shelf, _information, 96, 856, 960, 42, 28);
        Place(_shelf, new View { BackgroundColor = UiTheme.Line }, 96, 950, 1728, 2);
        Place(_shelf, _guide, 96, 960, 1728, 78, 27);
        Place(_shelf, _message, 96, 898, 1728, 48, 26, 16);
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

    private bool _detailsList, _detailsCover;

    private void LayoutShelfDetails(float scale)
    {
        bool list = _detailsList = LibraryUiStore.ListView;
        _detailsCover = LibraryUiStore.CoverArtEnabled;
        // Center the information block in the right column when artwork is disabled.
        int offset = list && !_detailsCover ? -220 : 0;
        void Detail(TextLabel label, int top, int height, int font)
        {
            label.HorizontalAlignment = list ? HorizontalAlignment.Center : HorizontalAlignment.Begin;
            label.Position = new Position((int)((list ? 1080 : 96) * scale), (int)((top + offset) * scale));
            label.WidthSpecification = (int)((list ? 738 : 1728) * scale);
            label.HeightSpecification = (int)(height * scale);
            label.PixelSize = font * scale;
        }
        Detail(_name, list ? 750 : 796, list ? 52 : 60, list ? 38 : 44);
        Detail(_information, list ? 810 : 856, 42, list ? 26 : 28);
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
            Highlight(_navigation[i], _zone == 0 && _column == i);
        }
        _navigation[c.Tab].TextColor = UiTheme.Ice;
        _underline.PositionX = (new[] { 410, 632, 847 })[c.Tab] * _unit;
        _clock.Text = DateTime.Now.ToString("HH:mm");
        var count = c.Indices.Length;
        if (_zone == 1) _column = Math.Min(_column, TvNavigation.LastTool(count, ShelfSize));
        var page = c.Cursor / ShelfSize;
        _gridStart = TvNavigation.GridStart(_gridStart, c.Cursor, count);
        var title = c.Query.Length > 0 ? c.Query : c.Tab == 0 ? Pick("Seus jogos","Your games","Tus juegos") : titles[c.Tab];
        _heading.Text = title + "   ·   " + count;
        var tools = new[] { Pick("Origem","Source","Origen"), c.Alphabetical ? "A – Z" : Pick("Ordenar","Sort","Ordenar"),
            LibraryUiStore.ListView ? Pick("Mosaico","Grid","Mosaico") : Pick("Lista","List","Lista"), _refreshing ? Pick("Atualizando…","Refreshing…","Actualizando…") : Pick("Atualizar","Refresh","Actualizar"), $"{page + 1} / {Math.Max(1, (count + ShelfSize - 1) / ShelfSize)}  ↓" };
        var shift = count > ShelfSize ? 0 : (int)(248 * _unit);
        for (var i = 0; i < tools.Length; i++)
        {
            if (i == 4 && count <= ShelfSize) { _tools[i].Hide(); continue; }
            _tools[i].Show();
            _tools[i].PositionX = toolX[i] * _unit + shift;
            _tools[i].Text = tools[i];
            var focus = _zone == 1 && _column == i;
            Highlight(_tools[i], focus);
            if (!focus)
            {
                _tools[i].BackgroundColor = UiTheme.Panel;
                _tools[i].TextColor = i == 3 ? UiTheme.Cyan : UiTheme.TextPrimary;
            }
        }
        for (int i = 0; i < ListRows; i++)
        {
            var (row, titleLabel, favorite) = _shelfRows[i];
            int pos = page * ShelfSize + i;
            if (!LibraryUiStore.ListView || pos >= count) { row.Hide(); continue; }
            int index = c.Indices[pos];
            var game = _games[index];
            titleLabel.Text = $"{pos + 1:D2}    {FriendlyName(game.DisplayName)}";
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
            // Reuse the six bound textures that stay visible after a one-row scroll.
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
        if (c.Selected is GameEntry selected)
        {
            _name.Text = FriendlyName(selected.DisplayName);
            var origin = selected.Path.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? titles[0] + " · " + UiStrings.TabNet : _romLabel;
            _information.Text = string.Join("   •   ", new[] { "PlayStation", selected.Serial, origin }.Where(t => !string.IsNullOrWhiteSpace(t)));
        }
        else
        {
            _name.Text = Pick("Nenhum jogo","No games","Sin juegos");
            _information.Text = _games.Count == 0 ? EmptyLibraryText() : Pick("Voltar para ver todos","Back to all games","Volver a todos");
            if (_zone >= 2) { _zone = 1; _column = 0; PaintShelf(); return; }
        }
        _guide.Text = _confirmExit ? Pick("Sair do aplicativo?  ·  OK para sair  ·  Voltar para cancelar","OK to exit  ·  Back to cancel","OK para salir  ·  Volver para cancelar") :
            GamesGuide();
        if (_searching) PaintKeyboard(); else _keyboard.Hide();
    }

    private string FavoriteLabel => _collection.Index >= 0 && _collection.Favorite(_collection.Index)
        ? Pick("Tirar dos favoritos", "Unfavorite", "Quitar de favoritos")
        : Pick("Favoritar", "Favorite", "Añadir a favoritos");

    private string GamesGuide()
    {
        var arrows = LibraryUiStore.ListView ? "↑ ↓" : "← → ↑ ↓";
        if (!CanPageGames)
            return Pick("← → ↑ ↓   Navegar     OK   Confirmar     Voltar", "← → ↑ ↓   Navigate     OK   Confirm     Back", "← → ↑ ↓   Navegar     OK   Confirmar     Volver");
        return arrows + Pick("   Navegar    OK   Jogar    X / □   Opções    Y / △   ",
                             "   Navigate    OK   Play    X / □   Settings    Y / △   ",
                             "   Navegar    OK   Jugar    X / □   Ajustes    Y / △   ") + FavoriteLabel +
            Pick("    L1 R1 / CH− CH+   Página    Voltar   Barra", "    L1 R1 / CH− CH+   Page    Back   Toolbar", "    L1 R1 / CH− CH+   Página    Volver   Barra");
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
            var row = Math.Clamp(_key / 9 + dy, 0, 4);
            var col = _key >= 36 && dy < 0 ? (_key - 36) * 2 : _key % 9;
            _key = row * 9 + Math.Clamp(col + dx, 0, row == 4 ? 3 : 8);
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
            if (_zone == 1) _lastTool = _column;
            var nextZone = Math.Clamp(_zone + dy, 0, _collection.Index < 0 ? 1 : 2);
            if (nextZone == _zone) return;
            _zone = nextZone;
            _column = _zone == 0 ? _collection.Tab : _zone == 1 ? _lastTool : 0;
        }
        else if (_zone == 2)
        {
            if (LibraryUiStore.ListView) return;
            MoveToGame(TvNavigation.GridHorizontal(_collection.Cursor, dx, _collection.Indices.Length));
            return;
        }
        else _column = Math.Clamp(_column + dx, 0, _zone == 0 ? 5 : TvNavigation.LastTool(_collection.Indices.Length, ShelfSize));
        PaintShelf();
    }

    private void FocusGames(bool keepRows = false)
    {
        if (!keepRows) _gridStart = _collection.Cursor / GridSize * GridSize;
        _zone = _collection.Index < 0 ? 1 : 2;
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
        if (_searching) _searching = false;
        else if (_confirmExit) _confirmExit = false;
        else if (_zone == 2)
        {
            _zone = 1;
            _column = 2;
            PaintShelf();
            return true;
        }
        else if (_collection.Query.Length > 0) _collection.Search("");
        else if (_collection.Tab != 0) _collection.SelectTab(0);
        else if (_collection.Index < 0 && _zone == 1)
        {
            _zone = 0; _column = 4; _confirmExit = true; PaintShelf(); return true;
        }
        FocusGames(keepRows: true);
        return true;
    }

    internal LibraryCommand ConfirmLibrary()
    {
        if (!OnShelf) return LibraryCommand.None;
        if (_searching)
        {
            if (_key == 39)
            {
                _collection.Search(_draft.Trim());
                _searching = false;
                FocusGames();
            }
            else
            {
                if (_key == 38) _draft = "";
                else if (_key == 37) _draft = _draft.Length == 0 ? "" : _draft[..^1];
                else if (_draft.Length < 48) _draft += _key == 36 ? " " : _keys[_key].Text;
                PaintKeyboard();
            }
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
                if (_column == 0) ShowPage(PageNet);
                else if (_column == 1) _collection.Sort();
                else if (_column == 2) { LibraryUiStore.ToggleView(); _lastTool = 2; FocusGames(); }
                else if (TvNavigation.Refresh(_zone, _column, _refreshing)) return LibraryCommand.Refresh;
                else if (_column == 3) return LibraryCommand.None;
                else
                {
                    var c = _collection;
                    var next = (c.Cursor / ShelfSize + 1) * ShelfSize;
                    c.Move((next >= c.Indices.Length ? 0 : next) - c.Cursor);
                    FocusGames();
                }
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
