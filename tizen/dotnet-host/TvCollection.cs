using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace PcsxTizenTv;

// The projection always points into the original scan, including after a refresh.
internal sealed class TvCollection
{
    private readonly string _directory;
    private readonly HashSet<string> _favorites = new(StringComparer.Ordinal);
    private readonly List<string> _history = new();
    private IReadOnlyList<GameEntry> _games = Array.Empty<GameEntry>();
    private string[] _keys = Array.Empty<string>();
    internal int[] Indices { get; private set; } = Array.Empty<int>();
    internal int Tab { get; private set; }
    internal string Query { get; private set; } = "";
    internal bool Alphabetical { get; private set; }
    internal int Cursor { get; private set; }
    internal int Index => Indices.Length == 0 ? -1 : Indices[Cursor];
    internal GameEntry? Selected => Index < 0 ? null : _games[Index];
    internal bool Favorite(int index) => _favorites.Contains(_keys[index]);

    internal TvCollection(string directory)
    {
        _directory = directory;
        if (directory.Length == 0) return;
        var file = Path.Combine(directory, "library-v4.txt");
        try
        {
            if (!File.Exists(file)) return;
            foreach (var line in File.ReadLines(file))
            {
                if (line.Length != 65) continue;
                var key = line.Substring(1);
                if (line[0] == 'F') _favorites.Add(key);
                if (line[0] == 'R' && _history.Count < 50 && !_history.Contains(key)) _history.Add(key);
            }
        }
        catch (Exception ex) { HostDiag.Fail("library-read", ex); }
    }

    private static string Key(GameEntry game)
    {
        using var sha = SHA256.Create();
        return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(game.Path))).Replace("-", "");
    }

    private bool Save()
    {
        if (_directory.Length == 0) return false;
        try
        {
            SettingsFile.Write(Path.Combine(_directory, "library-v4.txt"),
                string.Join("\n", _favorites.Select(k => "F" + k).Concat(_history.Select(k => "R" + k))));
            return true;
        }
        catch (Exception ex) { HostDiag.Fail("library-write", ex); return false; }
    }

    internal void SetGames(IReadOnlyList<GameEntry> games, string? path)
    {
        _games = games;
        _keys = games.Select(Key).ToArray();
        Filter(path);
    }

    internal void SelectTab(int tab)
    {
        Tab = tab;
        Query = "";
        Alphabetical = false;
        Cursor = 0;
        Filter(null);
    }

    internal void Search(string text)
    {
        Query = text;
        Cursor = 0;
        Filter(null);
    }

    internal void Sort()
    {
        Alphabetical = !Alphabetical;
        Filter(Selected?.Path);
    }

    internal void Move(int step)
    {
        if (Indices.Length > 0) Cursor = Math.Clamp(Cursor + step, 0, Indices.Length - 1);
    }

    internal bool Toggle()
    {
        if (Index < 0) return false;
        var key = _keys[Index];
        if (!_favorites.Remove(key)) _favorites.Add(key);
        Filter(Selected?.Path);
        return Save();
    }

    internal bool Played(GameEntry game)
    {
        var key = Key(game);
        _history.Remove(key);
        _history.Insert(0, key);
        if (_history.Count > 50) _history.RemoveAt(50);
        if (Tab == 1) Filter(game.Path);
        return Save();
    }

    private void Filter(string? path)
    {
        IEnumerable<int> ids = Enumerable.Range(0, _games.Count);
        if (Tab == 1)
        {
            var ranks = _history.Select((key, i) => (key, i)).ToDictionary(pair => pair.key, pair => pair.i);
            ids = ids.Where(i => ranks.ContainsKey(_keys[i])).OrderBy(i => ranks[_keys[i]]);
        }
        if (Tab == 2) ids = ids.Where(Favorite);
        if (Query.Length > 0) ids = ids.Where(i => _games[i].DisplayName.IndexOf(Query, StringComparison.OrdinalIgnoreCase) >= 0);
        if (Alphabetical) ids = ids.OrderBy(i => _games[i].DisplayName, StringComparer.CurrentCultureIgnoreCase);
        Indices = ids.ToArray();
        var match = Array.FindIndex(Indices, i => _games[i].Path == path);
        Cursor = match >= 0 ? match : Math.Min(Cursor, Math.Max(0, Indices.Length - 1));
    }
}
