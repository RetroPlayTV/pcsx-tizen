// Headless NUI controls for exercising the actual pause menu and its focus state.
namespace Tizen.NUI
{
    internal record Color(float R, float G, float B, float A)
    {
        internal static readonly Color Transparent = new(0, 0, 0, 0);
    }
    internal record Position(int X, int Y);
    internal record Size(int Width, int Height);
    internal record Size2D(int Width, int Height);
    internal record Extents(int Left, int Right, int Top, int Bottom);
    internal enum ResizePolicyType { Fixed, FillToParent }
    internal enum HorizontalAlignment { Begin, Center }
    internal enum VerticalAlignment { Center }
    internal class Window
    {
        public static Window Instance { get; } = new();
        public Size2D WindowSize { get; set; } = new(1920, 1080);
    }
}

namespace Tizen.NUI.BaseComponents
{
    internal class View
    {
        public List<View> Children { get; } = new();
        public bool Visible { get; private set; } = true;
        public Color? BackgroundColor, BorderlineColor;
        public float BorderlineWidth, CornerRadius;
        public ResizePolicyType WidthResizePolicy, HeightResizePolicy;
        public Size Size = new(0, 0);
        public Position Position = new(0, 0);
        public void Add(View view) => Children.Add(view);
        public void Remove(View view) => Children.Remove(view);
        public void Show() => Visible = true;
        public void Hide() => Visible = false;
        public void Raise() { }
        public void Dispose() { }
    }

    internal class TextLabel : View
    {
        public string Text = "";
        public float PointSize, PixelSize;
        public Color? TextColor;
        public bool MultiLine, Ellipsis;
        public HorizontalAlignment HorizontalAlignment;
        public VerticalAlignment VerticalAlignment;
        public Extents? Padding;
    }
}
