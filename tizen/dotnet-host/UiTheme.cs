using Tizen.NUI;

namespace PcsxTizenTv;

/// <summary>Paleta PCSX TV — minimalista, tecnológica. Ver docs/UI_PALETTE.md.</summary>
internal static class UiTheme
{
    // --- Tokens oficiais ---
    internal static readonly Color Cyan = Rgb(0x78, 0xED, 0xFF);        // #78EDFF seleção / marca
    internal static readonly Color BlueDeep = Rgb(0x23, 0x54, 0x79);    // #235479 botões activos
    internal static readonly Color NightBlack = Rgb(0x0B, 0x10, 0x1A);   // #0B101A fundo
    internal static readonly Color NightPanel = Rgb(0x10, 0x20, 0x38);   // #102038 painéis
    internal static readonly Color Ice = Rgb(0xF1, 0xF5, 0xF9);           // #F1F5F9 texto principal
    internal static readonly Color Slate = Rgb(0xBD, 0xCD, 0xE2);       // #BDCDE2 texto secundário
    internal static readonly Color Line = Rgb(0x28, 0x35, 0x48);        // #283548 bordas

    // --- Shell (biblioteca, definições, splash) ---
    internal static readonly Color Bg = NightBlack;
    internal static readonly Color Panel = NightPanel;
    internal static readonly Color Header = NightPanel;
    internal static readonly Color Accent = BlueDeep;
    internal static readonly Color AccentSoft = Rgba(0x02, 0x84, 0xC7, 0.32f);
    internal static readonly Color RowSelected = BlueDeep;
    internal static readonly Color TextPrimary = Ice;
    internal static readonly Color TextOnAccent = Ice;
    internal static readonly Color TextMuted = Slate;
    internal static readonly Color TextDim = Rgb(0x6B, 0x7A, 0x8F);
    internal static readonly Color ProgressTrack = Line;
    internal static readonly Color FocusBorder = Cyan;
    internal static readonly Color FocusRing = Cyan;
    internal static readonly Color FavoriteStar = Rgb(0xFF, 0xD5, 0x4A);
    internal static readonly Color FocusGlow = Rgba(0x38, 0xBD, 0xF8, 0.34f);
    internal static readonly Color ShelfShadow = Line;
    internal static readonly Color TileUnfocused = Rgb(0x0F, 0x16, 0x22);

    internal static readonly Color MenuScrim = Rgba(0x02, 0x08, 0x16, 0.46f);
    internal static readonly Color MenuPanel = NightPanel;
    internal static readonly Color MenuRowIdle = Rgba(0x13, 0x1C, 0x2B, 0.72f);
    internal static readonly Color MenuRowFocus = RowSelected;

    /// <summary>Biblioteca cinematográfica — fundo profundo, acento ciano.</summary>
    internal static readonly Color OplBg = NightBlack;
    internal static readonly Color OplBar = Rgba(0x13, 0x1C, 0x2B, 0.94f);
    internal static readonly Color OplListScrim = Rgba(0x0B, 0x10, 0x1A, 0.78f);
    internal static readonly Color OplDim = Rgba(0x0B, 0x10, 0x1A, 0.52f);
    internal static readonly Color OplSelected = Cyan;
    internal static readonly Color OplList = Rgba(0x94, 0xA3, 0xB8, 0.88f);
    internal static readonly Color OplPreviewFrame = Rgba(0x13, 0x1C, 0x2B, 0.96f);
    internal static readonly Color OplFrameBorder = Rgba(0x38, 0xBD, 0xF8, 0.88f);

    internal static Color Rgb(int r, int g, int b) =>
        new(r / 255f, g / 255f, b / 255f, 1f);

    internal static Color Rgba(int r, int g, int b, float a) =>
        new(r / 255f, g / 255f, b / 255f, a);
}
