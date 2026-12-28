using System;
namespace PcsxTizenTv;

internal static class TvNavigation
{
    internal const int ListRows = 20;
    internal const int GridColumns = 8;
    internal const int GridSize = GridColumns * 3;

    // Four wide actions below the 9-column keyboard. Aim at the nearest centre.
    internal static int KeyboardStep(int key, int dx, int dy)
    {
        int row = key / 9, column = key % 9;
        if (row == 3 && dy > 0) return 36 + (2 * column + 1) * 4 / 18;
        if (row == 4 && dy < 0) return 27 + (column * 2 + 1) * 9 / 8;
        return Math.Clamp(row + dy, 0, 4) * 9 + Step(column, dx, row == 4 ? 4 : 9);
    }

    internal static int EditJump(bool port, int bits, int edge) =>
        PadPageDirection(bits, edge) * (port ? 100 : 10) +
        PadLetterDirection(bits, edge) * (port ? 1000 : 50);

    internal static int SearchShortcut(int bits, int edge)
    {
        if ((bits & (1 << PadState.Select)) != 0 || PadMenuButtons.FromEdge(edge) == PadMenuAction.Back) return -1;
        if ((edge & (1 << PadState.Start)) != 0) return 39;
        if (GameSettingsPressed(bits, edge)) return 37;
        return FavoritePressed(bits, edge) ? 36 : -1;
    }

    // Return -1 at either end of the collection.
    internal static int GridVertical(int cursor, int direction, int count)
    {
        if (count <= 0) return -1;
        int rowStart = cursor - cursor % GridColumns + direction * GridColumns;
        if (rowStart < 0 || rowStart >= count) return -1;
        return Math.Min(rowStart + cursor % GridColumns, count - 1);
    }

    internal static int ListVertical(int cursor, int direction, int count)
    {
        int next = cursor + direction;
        return next >= 0 && next < count ? next : -1;
    }

    internal enum HorizontalTarget { Game, Layout, Alphabet }

    internal static HorizontalTarget ShelfHorizontal(bool list, int cursor, int direction, int count)
    {
        if (direction == 0 || cursor < 0 || cursor >= count) return HorizontalTarget.Game;
        if (!list && GridHorizontal(cursor, direction, count) != cursor) return HorizontalTarget.Game;
        return direction < 0 ? HorizontalTarget.Layout : HorizontalTarget.Alphabet;
    }

    internal static int GridHorizontal(int cursor, int direction, int count)
    {
        if (count <= 0) return 0;
        int first = cursor - cursor % GridColumns;
        return Math.Clamp(cursor + direction, first, Math.Min(first + GridColumns, count) - 1);
    }

    // Keep overlapping rows on screen when the cursor crosses an edge.
    internal static int GridStart(int start, int cursor, int count)
    {
        if (count <= GridSize) return 0;
        int row = cursor - cursor % GridColumns;
        int span = GridSize - GridColumns;
        int last = (count - 1) / GridColumns * GridColumns - span;
        return Math.Clamp(Math.Clamp(start, row - span, row), 0, last);
    }

    // Libretro X is the north face button (Xbox Y / PlayStation Triangle).
    internal static bool FavoritePressed(int bits, int edge) =>
        (edge & (1 << PadState.X)) != 0 && (bits & (1 << PadState.Select)) == 0;

    // Libretro Y is the west face button (Xbox X / PlayStation Square).
    internal static bool GameSettingsPressed(int bits, int edge) =>
        (edge & (1 << PadState.Y)) != 0 && (bits & (1 << PadState.Select)) == 0;

    internal static int PadLetterDirection(int bits, int edge)
    {
        if ((bits & (1 << PadState.Select)) != 0) return 0;
        return ((edge >> PadState.R2) & 1) - ((edge >> PadState.L2) & 1);
    }

    internal static int PadPageDirection(int bits, int edge)
    {
        if ((bits & (1 << PadState.Select)) != 0) return 0;
        return ((edge >> PadState.R) & 1) - ((edge >> PadState.L) & 1);
    }

    // The extra stop is the visible Back action, before the first or after the last row.
    internal static int SettingsStep(int row, int direction, int count) =>
        count <= 0 ? -1 : Step(row + 1, direction, count + 1) - 1;

    internal static int Step(int index, int delta, int count) =>
        count <= 0 ? 0 : ((index + delta) % count + count) % count;

    internal static int Page(int index, int direction, int count, int pageSize)
    {
        if (count <= 0 || pageSize <= 0) return 0;
        int page = index / pageSize;
        int target = Math.Clamp(page + direction, 0, (count - 1) / pageSize);
        return Math.Min(target * pageSize + index % pageSize, count - 1);
    }
    internal static bool Refresh(int zone, int column, bool busy) => zone == 3 && column == 1 && !busy;
}
