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
    internal const string Alphabet = "#ABCDEFGHIJKLMNOPQRSTUVWXYZ";
    private readonly int[] _firstByLetter = new int[Alphabet.Length];
    private int[] _letters = Array.Empty<int>();
    internal int CurrentLetter => Index < 0 ? 0 : _letters[Index];
    internal bool HasLetter(int letter) => Indices.Length > 0 && _firstByLetter[letter] >= 0;

    internal static string Title(string name) =>
        name.StartsWith("usb ", StringComparison.OrdinalIgnoreCase) ||
        name.StartsWith("net ", StringComparison.OrdinalIgnoreCase) ? name[4..] : name;

    private static int Letter(string name)
    {
        var title = Title(name).TrimStart().Normalize(NormalizationForm.FormD);
        return title.Length == 0 ? 0 : Math.Max(0, Alphabet.IndexOf(char.ToUpperInvariant(title[0])));
    }

    internal const int PreviousPage = 27, NextPage = 28;
    internal bool CanFocus(int column, int size) => column switch
    {
        PreviousPage or NextPage => Indices.Length > size,
        >= 0 and < PreviousPage => HasLetter(column),
        _ => false
    };

    internal int StepStrip(int column, int direction, int size)
    {
        if (direction == 0 || Indices.Length == 0) return column;
        do { column = TvNavigation.Step(column, Math.Sign(direction), NextPage + 1); }
        while (!CanFocus(column, size));
        return column;
    }

    internal void TurnPage(int direction, int size)
    {
        if (size <= 0 || Indices.Length <= size) return;
        var pages = (Indices.Length + size - 1) / size;
        Cursor = TvNavigation.Step(Cursor / size, direction, pages) * size;
    }

    internal int NextLetter(int from, int direction)
    {
        for (var i = 1; i <= Alphabet.Length; i++)
        {
            var candidate = TvNavigation.Step(from, i * direction, Alphabet.Length);
            if (HasLetter(candidate)) return candidate;
        }
        return from;
    }

    internal void JumpToLetter(int letter)
    {
        if (HasLetter(letter)) Cursor = _firstByLetter[letter];
    }

    internal int Tab { get; private set; }
    internal string Query { get; private set; } = "";
    internal int Cursor { get; private set; }
    internal int Index => Indices.Length == 0 ? -1 : Indices[Cursor];
    internal GameEntry? Selected => Index < 0 ? null : _games[Index];
    internal bool Favorite(int index) => _favorites.Contains(_keys[index]);

    internal IEnumerable<IEnumerable<GameEntry>> CoverPages(int first, int size)
    {
        if (first < 0 || size <= 0) yield break;
        for (var page = 0; page < 3 && first < Indices.Length; page++, first += size)
            yield return Indices.Skip(first).Take(size).Select(i => _games[i]);
    }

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
        _letters = games.Select(g => Letter(g.DisplayName)).ToArray();
        Filter(path);
    }

    internal void SelectTab(int tab)
    {
        Tab = tab;
        Query = "";
        Cursor = 0;
        Filter(null);
    }

    internal void Search(string text)
    {
        Query = text;
        Cursor = 0;
        Filter(null);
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
        if (Tab != 1) ids = ids.OrderBy(i => Title(_games[i].DisplayName), StringComparer.CurrentCultureIgnoreCase);
        Indices = ids.ToArray();
        Array.Fill(_firstByLetter, -1);
        for (int i = 0; i < Indices.Length; i++)
        {
            var letter = _letters[Indices[i]];
            if (_firstByLetter[letter] < 0) _firstByLetter[letter] = i;
        }
        var match = Array.FindIndex(Indices, i => _games[i].Path == path);
        Cursor = match >= 0 ? match : Math.Min(Cursor, Math.Max(0, Indices.Length - 1));
    }
}
