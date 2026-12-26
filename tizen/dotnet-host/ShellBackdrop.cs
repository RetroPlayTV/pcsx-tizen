using System;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;

namespace PcsxTizenTv;

/// <summary>Fundo PCSX TV partilhado (shell 4K redimensionado na GPU).</summary>
internal static class ShellBackdrop
{
    internal const int BackdropDecodeEdge = 1920;

    internal static ImageView CreateLayer()
    {
        return new ImageView
        {
            FittingMode = FittingModeType.ScaleToFill,
            Opacity = 1f,
            SynchronousLoading = false,
            WidthResizePolicy = ResizePolicyType.FillToParent,
            HeightResizePolicy = ResizePolicyType.FillToParent,
        };
    }

    internal static void LayoutFull(ImageView layer, int w, int h)
    {
        layer.PositionX = 0;
        layer.PositionY = 0;
        layer.WidthResizePolicy = ResizePolicyType.Fixed;
        layer.HeightResizePolicy = ResizePolicyType.Fixed;
        layer.WidthSpecification = Math.Max(1, w);
        layer.HeightSpecification = Math.Max(1, h);
    }

    internal static void Ensure(ImageView layer, ref string cachePath, Action? onReady = null)
    {
        var path = LibraryAssets.ShellBackgroundPath();
        if (string.IsNullOrEmpty(path))
        {
            layer.Hide();
            return;
        }

        if (string.Equals(cachePath, path, StringComparison.Ordinal)
            && CoverArtPixmap.IsBoundTo(layer, path)
            && CoverArtPixmap.HasDisplayUrl(layer))
        {
            layer.FittingMode = FittingModeType.ScaleToFill;
            layer.Opacity = 1f;
            layer.Show();
            layer.Lower();
            onReady?.Invoke();
            return;
        }

        cachePath = path;
        CoverArtUi.Apply(
            layer,
            null,
            path,
            "PCSX TV",
            CoverArtUi.Profile.Backdrop,
            ok =>
            {
                if (!ok)
                {
                    layer.Hide();
                    return;
                }

                layer.FittingMode = FittingModeType.ScaleToFill;
                layer.Opacity = 1f;
                layer.Show();
                layer.Lower();
                onReady?.Invoke();
            },
            BackdropDecodeEdge);
    }
}