using System;
using System.IO;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;

namespace PcsxTizenTv;

/// <summary>Capas via textura NUI (CoverArtPixmap). Não usar caminho absoluto em ResourceUrl na TV.</summary>
internal static class CoverArtUi
{
    internal enum Profile { ListThumb, Preview, Backdrop, Shelf }

    internal static void Apply(ImageView art, TextLabel? initial, string? path, string displayName, Profile profile) =>
        Apply(art, initial, path, displayName, profile, null);

    internal static void Apply(
        ImageView art,
        TextLabel? initial,
        string? path,
        string displayName,
        Profile profile,
        Action<bool>? settled,
        int maxDecodeEdge = CoverArtPixmap.DefaultMaxDecodeEdge)
    {
        if (initial != null)
            initial.Text = InitialLetter(displayName);

        if (string.IsNullOrEmpty(path) || !File.Exists(path))
        {
            CoverArtPixmap.Release(art);
            Clear(art);
            initial?.Show();
            settled?.Invoke(false);
            return;
        }

        var previewScope = profile is Profile.Preview or Profile.Backdrop;
        if (CoverArtPixmap.IsBoundTo(art, path) && CoverArtPixmap.PresentIfBound(art, initial))
        {
            settled?.Invoke(true);
            return;
        }

        CoverArtPixmap.BindFromFileAsync(art, initial, path, settled, previewScope, maxDecodeEdge, profile == Profile.Shelf);
    }

    internal static bool Ready(ImageView art) => CoverArtPixmap.IsVisible(art);

    internal static void Clear(ImageView art)
    {
        CoverArtPixmap.Release(art);
        art.ResourceUrl = string.Empty;
        art.Hide();
    }

    internal static string InitialLetter(string displayName)
    {
        if (displayName.StartsWith("usb ", StringComparison.OrdinalIgnoreCase) ||
            displayName.StartsWith("net ", StringComparison.OrdinalIgnoreCase))
            displayName = displayName[4..];
        foreach (var ch in displayName)
            if (char.IsLetterOrDigit(ch))
                return char.ToUpperInvariant(ch).ToString();
        return "?";
    }
}