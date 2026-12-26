using System;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;

namespace PcsxTizenTv;

/// <summary>Barra segmentada PCSX TV (ciano / painel).</summary>
internal sealed class PsxSegmentProgress
{
    internal const int Segments = 8;

    private readonly View _row;
    private readonly View[] _blocks = new View[Segments];

    internal View Root => _row;

    internal PsxSegmentProgress(View parent)
    {
        _row = new View { BackgroundColor = Color.Transparent };
        parent.Add(_row);
        for (var i = 0; i < Segments; i++)
        {
            var b = new View
            {
                BackgroundColor = UiTheme.TileUnfocused,
                BorderlineWidth = 1f,
                BorderlineColor = UiTheme.ShelfShadow,
            };
            _blocks[i] = b;
            _row.Add(b);
        }
    }

    internal void Layout(int barX, int barY, int barW, int height = 14)
    {
        const int gap = 8;
        var segW = Math.Max(12, (barW - gap * (Segments - 1)) / Segments);
        _row.PositionX = barX;
        _row.PositionY = barY;
        _row.WidthSpecification = barW;
        _row.HeightSpecification = height;
        for (var i = 0; i < Segments; i++)
        {
            var b = _blocks[i];
            b.PositionX = i * (segW + gap);
            b.PositionY = 0;
            b.WidthSpecification = segW;
            b.HeightSpecification = height;
        }
    }

    internal void SetDeterminate(float value01)
    {
        var lit = (int)MathF.Ceiling(Math.Clamp(value01, 0f, 1f) * Segments);
        for (var i = 0; i < Segments; i++)
        {
            var on = i < lit;
            _blocks[i].BackgroundColor = on ? UiTheme.FocusBorder : UiTheme.TileUnfocused;
            _blocks[i].BorderlineColor = on ? UiTheme.OplFrameBorder : UiTheme.ShelfShadow;
        }
    }

    /// <summary>Um bloco “corre” quando o progresso real é desconhecido.</summary>
    internal void SetIndeterminate(int step)
    {
        var idx = (step % Segments + Segments) % Segments;
        for (var i = 0; i < Segments; i++)
        {
            var on = i == idx;
            _blocks[i].BackgroundColor = on ? UiTheme.FocusRing : UiTheme.TileUnfocused;
            _blocks[i].BorderlineColor = on ? UiTheme.FocusBorder : UiTheme.ShelfShadow;
        }
    }
}