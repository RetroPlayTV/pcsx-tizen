using System;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;

namespace PcsxTizenTv;

/// <summary>View transparente que recebe foco de teclado/comando na shell NUI (GL por cima engole input).</summary>
internal sealed class TvKeyFocusLayer
{
    internal event Action<string?, int, Key.StateType>? KeyPressed;

    internal TvKeyFocusLayer()
    {
        Root = new View
        {
            BackgroundColor = Color.Transparent,
            WidthResizePolicy = ResizePolicyType.FillToParent,
            HeightResizePolicy = ResizePolicyType.FillToParent,
            Focusable = true,
        };
        Root.KeyEvent += OnKey;
        Root.Hide();
    }

    internal View Root { get; }

    internal void Layout(Size2D size)
    {
        Root.WidthSpecification = (int)size.Width;
        Root.HeightSpecification = (int)size.Height;
    }

    internal void Show()
    {
        Root.Show();
        Root.Raise();
        try
        {
            Root.KeyInputFocus = true;
        }
        catch (Exception ex)
        {
            HostDiag.Fail("key-focus", ex);
        }
    }

    private bool OnKey(object? sender, View.KeyEventArgs e)
    {
        KeyPressed?.Invoke(e.Key.KeyPressedName, e.Key.KeyCode, e.Key.State);
        return true;
    }

    internal void Hide()
    {
        try
        {
            Root.KeyInputFocus = false;
        }
        catch
        {
            // best-effort
        }

        Root.Hide();
    }
}