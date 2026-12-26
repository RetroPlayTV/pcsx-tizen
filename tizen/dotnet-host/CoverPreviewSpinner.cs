using System;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;

namespace PcsxTizenTv;

/// <summary>Loading circular no preview de capa (pontos em anel).</summary>
internal sealed class CoverPreviewSpinner
{
    private const int Dots = 8;
    private const int DotSize = 10;

    private readonly View _root;
    private readonly View[] _dots = new View[Dots];
    private int _step;

    internal View Root => _root;

    internal CoverPreviewSpinner(View parent)
    {
        _root = new View { BackgroundColor = Color.Transparent };
        parent.Add(_root);
        for (var i = 0; i < Dots; i++)
        {
            var dot = new View
            {
                BackgroundColor = UiTheme.OplSelected,
                Opacity = 0.25f,
                BorderlineWidth = 0f,
            };
            _dots[i] = dot;
            _root.Add(dot);
        }

        _root.Hide();
    }

    internal void Layout(int x, int y, int size)
    {
        size = Math.Max(48, size);
        _root.PositionX = x;
        _root.PositionY = y;
        _root.WidthSpecification = size;
        _root.HeightSpecification = size;
        var cx = size * 0.5f;
        var cy = size * 0.5f;
        var radius = size * 0.5f - DotSize - 2f;
        for (var i = 0; i < Dots; i++)
        {
            var a = (i / (float)Dots) * MathF.PI * 2f - MathF.PI * 0.5f;
            var px = (int)(cx + MathF.Cos(a) * radius - DotSize * 0.5f);
            var py = (int)(cy + MathF.Sin(a) * radius - DotSize * 0.5f);
            var dot = _dots[i];
            dot.PositionX = px;
            dot.PositionY = py;
            dot.WidthSpecification = DotSize;
            dot.HeightSpecification = DotSize;
        }
    }

    internal void Step()
    {
        _step = (_step + 1) % Dots;
        for (var i = 0; i < Dots; i++)
        {
            var dist = (i - _step + Dots) % Dots;
            var dot = _dots[i];
            if (dist == 0)
            {
                dot.Opacity = 1f;
                dot.BackgroundColor = UiTheme.FocusRing;
            }
            else if (dist == 1 || dist == Dots - 1)
            {
                dot.Opacity = 0.65f;
                dot.BackgroundColor = UiTheme.OplSelected;
            }
            else
            {
                dot.Opacity = 0.22f + 0.08f * (Dots - dist);
                dot.BackgroundColor = UiTheme.OplSelected;
            }
        }
    }
}