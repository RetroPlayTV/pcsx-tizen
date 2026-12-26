using System;
using System.Collections.Generic;
using System.IO;
using IoPath = System.IO.Path;
using System.Runtime.InteropServices;
using System.Threading;
using StbImageSharp;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;

namespace PcsxTizenTv;

/// <summary>Capas na TV via PixelBuffer / Texture URL — decode Stb (sem ImageSharp na TV), bind na UI.</summary>
internal static class CoverArtPixmap
{
    internal const int DefaultMaxDecodeEdge = 384;
    private const int DefaultMaxEdge = DefaultMaxDecodeEdge;

    private static readonly Dictionary<int, Holder> ByView = new();
    private static readonly Dictionary<int, int> ViewTicket = new();
    private static readonly HashSet<int> Presented = new();
    private static readonly object TicketGate = new();

    private sealed class Holder : IDisposable
    {
        internal string? SourcePath;
        internal PixelBuffer? Pixel;
        internal PixelData? Data;
        internal ImageUrl? Url;
        internal Texture? Texture;
        internal NuiTextureUrlLease? Lease;

        public void Dispose()
        {
            Lease?.Dispose();
            Url?.Dispose();
            Data?.Dispose();
            Texture?.Dispose();
            Pixel?.Dispose();
            Lease = null;
            Url = null;
            Data = null;
            Texture = null;
            Pixel = null;
        }
    }

    internal static bool IsBound(ImageView view) =>
        ByView.ContainsKey(view.GetHashCode()) && !string.IsNullOrEmpty(view.ResourceUrl);

    internal static bool IsBoundTo(ImageView view, string path)
    {
        if (string.IsNullOrEmpty(path))
            return false;
        var key = view.GetHashCode();
        if (!ByView.TryGetValue(key, out var holder) || string.IsNullOrEmpty(holder.SourcePath))
            return false;
        try
        {
            return string.Equals(holder.SourcePath, IoPath.GetFullPath(path), StringComparison.Ordinal)
                && !string.IsNullOrEmpty(view.ResourceUrl);
        }
        catch
        {
            return false;
        }
    }

    internal static bool HasDisplayUrl(ImageView view) =>
        IsBound(view) && !string.IsNullOrEmpty(view.ResourceUrl) &&
        !view.ResourceUrl.StartsWith("file:", StringComparison.OrdinalIgnoreCase);

    internal static bool IsVisible(ImageView view)
    {
        if (!HasDisplayUrl(view))
            return false;
        var key = view.GetHashCode();
        return view.IsResourceReady() || Presented.Contains(key);
    }

    internal static void BindFromFileAsync(
        ImageView view,
        TextLabel? initial,
        string path,
        Action<bool>? done,
        bool previewScope,
        int maxEdge = DefaultMaxEdge, bool shelf = false)
    {
        var viewKey = view.GetHashCode();
        int ticket;
        lock (TicketGate)
            ViewTicket[viewKey] = ticket = ViewTicket.TryGetValue(viewKey, out var prev) ? prev + 1 : 1;

        ReleaseBound(view);
        Presented.Remove(viewKey);
        view.Hide();
        initial?.Show();

        var full = IoPath.GetFullPath(path);
        new Thread(() =>
        {
            var rgba = DecodeRgba(full, out var w, out var h, maxEdge);
            if (shelf && rgba != null) rgba = CoverArtRaster.SquarePreview(rgba, w, ref h);
            ElmSharp.EcoreMainloop.PostAndWakeUp(() =>
                FinishBind(view, initial, full, rgba, w, h, done, viewKey, ticket));
        })
        { IsBackground = true, Name = "cover-decode" }.Start();
    }

    private static void FinishBind(
        ImageView view,
        TextLabel? initial,
        string full,
        byte[]? rgba,
        int w,
        int h,
        Action<bool>? done,
        int viewKey,
        int ticket)
    {
        lock (TicketGate)
        {
            if (!ViewTicket.TryGetValue(viewKey, out var cur) || cur != ticket)
                return;
        }

        try
        {
            if (rgba == null)
            {
                if (!File.Exists(full))
                    HostDiag.NoteOnce("cover-miss", "capa ausente " + IoPath.GetFileName(full));
                else
                    HostDiag.NoteOnce("cover-decode", "decode falhou " + IoPath.GetFileName(full));
                done?.Invoke(false);
                initial?.Show();
                return;
            }

            if (Bind(view, full, rgba, w, h))
            {
                PresentIfBound(view, initial);
                var hasUrl = HasDisplayUrl(view);
                var ready = view.IsResourceReady();
                HostDiag.NoteOnce(ready ? "cover-show" : "cover-wait",
                    ready ? "capa ok " + w + "x" + h : hasUrl ? "capa tex aguardando" : "capa url falhou");
                done?.Invoke(hasUrl);
                return;
            }

            HostDiag.NoteOnce("cover-bind", "bind falhou " + IoPath.GetFileName(full));
        }
        catch (Exception ex)
        {
            HostDiag.Fail("cover-pixmap-ui", ex);
        }

        Release(view);
        view.Hide();
        initial?.Show();
        done?.Invoke(false);
    }

    internal static bool TryProbeDecode(string path) =>
        DecodeRgba(path, out _, out _, DefaultMaxEdge) != null;

    internal static byte[]? DecodeRgba(string path, out int w, out int h, int maxEdge = DefaultMaxEdge)
    {
        w = 0;
        h = 0;
        try
        {
            byte[] bytes;
            using (var f = File.OpenRead(path))
            {
                using var ms = new MemoryStream();
                f.CopyTo(ms);
                bytes = ms.ToArray();
            }

            var result = ImageResult.FromMemory(bytes, ColorComponents.RedGreenBlueAlpha);
            if (result.Data == null || result.Width < 2 || result.Height < 2)
                return null;

            var rgba = DownscaleRgba(result.Data, result.Width, result.Height, maxEdge, out w, out h);
            return rgba;
        }
        catch (Exception ex)
        {
            HostDiag.FailOnce("cover-stb", ex);
            return null;
        }
    }

    private static byte[]? DownscaleRgba(byte[] src, int sw, int sh, int maxEdge, out int w, out int h)
    {
        w = sw;
        h = sh;
        if (Math.Max(sw, sh) <= maxEdge)
            return (byte[])src.Clone();

        var scale = maxEdge / (float)Math.Max(sw, sh);
        w = Math.Max(2, (int)MathF.Round(sw * scale));
        h = Math.Max(2, (int)MathF.Round(sh * scale));
        var dst = new byte[w * h * 4];
        for (var y = 0; y < h; y++)
        {
            var sy = Math.Min(sh - 1, y * sh / h);
            for (var x = 0; x < w; x++)
            {
                var sx = Math.Min(sw - 1, x * sw / w);
                var si = (sy * sw + sx) * 4;
                var di = (y * w + x) * 4;
                dst[di] = src[si];
                dst[di + 1] = src[si + 1];
                dst[di + 2] = src[si + 2];
                dst[di + 3] = src[si + 3];
            }
        }

        return dst;
    }

    internal static bool Bind(ImageView view, string sourcePath, byte[] rgba, int w, int h)
    {
        if (rgba == null || rgba.Length != w * h * 4)
            return false;
        try
        {
            var key = view.GetHashCode();
            if (ByView.TryGetValue(key, out var old))
                old.Dispose();

            var pixel = new PixelBuffer((uint)w, (uint)h, PixelFormat.RGBA8888);
            var ptr = pixel.GetBuffer();
            if (ptr == IntPtr.Zero)
            {
                pixel.Dispose();
                return false;
            }

            Marshal.Copy(rgba, 0, ptr, rgba.Length);
            var holder = new Holder { Pixel = pixel, SourcePath = sourcePath };

            if (TryBindTexture(view, holder))
            {
                ByView[key] = holder;
                HostDiag.NoteOnce("cover-tex", "capa tex ok");
                return true;
            }

            if (TryBindPixelData(view, holder))
            {
                ByView[key] = holder;
                HostDiag.NoteOnce("cover-pixel", "capa pixel ok");
                return true;
            }

            holder.Dispose();
            return false;
        }
        catch (Exception ex)
        {
            HostDiag.Fail("cover-pixmap-bind", ex);
            return false;
        }
    }

    private static bool TryBindPixelData(ImageView view, Holder holder)
    {
        try
        {
            holder.Data = holder.Pixel!.CreatePixelData();
            holder.Url = holder.Data.GenerateUrl();
            var url = holder.Url.ToString();
            if (string.IsNullOrEmpty(url))
                return false;
            view.Opacity = 1f;
            view.SynchronousLoading = true;
            view.ResourceUrl = url;
            view.SynchronousLoading = false;
            return !string.IsNullOrEmpty(view.ResourceUrl);
        }
        catch (Exception ex)
        {
            HostDiag.Fail("cover-pixmap-url", ex);
            return false;
        }
    }

    internal static bool PresentIfBound(ImageView view, TextLabel? initial)
    {
        if (!HasDisplayUrl(view))
            return false;
        view.Opacity = 1f;
        var key = view.GetHashCode();
        if (!Presented.Contains(key))
        {
            view.Show();
            view.Raise();
            initial?.Hide();
            Presented.Add(key);
        }

        return view.IsResourceReady();
    }

    internal static void Nudge(ImageView view)
    {
        if (!HasDisplayUrl(view) || view.IsResourceReady())
            return;
        if (!ByView.TryGetValue(view.GetHashCode(), out var holder) || holder.Pixel == null || holder.Texture == null)
            return;
        PixelData? frame = null;
        try
        {
            frame = holder.Pixel.CreatePixelData();
            holder.Texture.Upload(frame);
        }
        catch (Exception ex)
        {
            HostDiag.FailOnce("cover-nudge", ex);
        }
        finally
        {
            frame?.Dispose();
        }
    }

    private static bool TryBindTexture(ImageView view, Holder holder)
    {
        try
        {
            var w = holder.Pixel!.GetWidth();
            var h = holder.Pixel!.GetHeight();
            var texture = new Texture(TextureType.TEXTURE_2D, PixelFormat.RGBA8888, w, h);
            var uploaded = false;
            try
            {
                using var frame = holder.Pixel.CreatePixelData();
                uploaded = texture.Upload(frame);
            }
            catch (Exception ex)
            {
                HostDiag.Fail("cover-pixmap-upload", ex);
            }

            if (!uploaded)
            {
                texture.Dispose();
                return false;
            }

            var lease = NuiTextureUrl.TryCreate(texture);
            if (lease == null || string.IsNullOrEmpty(lease.Url))
            {
                lease?.Dispose();
                texture.Dispose();
                return false;
            }

            holder.Texture = texture;
            holder.Lease = lease;
            view.Opacity = 1f;
            view.SynchronousLoading = true;
            view.ResourceUrl = lease.Url;
            view.SynchronousLoading = false;
            return true;
        }
        catch (Exception ex)
        {
            HostDiag.Fail("cover-pixmap-tex", ex);
            return false;
        }
    }

    internal static void Release(ImageView view)
    {
        var key = view.GetHashCode();
        lock (TicketGate)
        {
            if (ViewTicket.TryGetValue(key, out var ticket)) ViewTicket[key] = ticket + 1;
        }
        ReleaseBound(view);
    }

    private static void ReleaseBound(ImageView view)
    {
        var key = view.GetHashCode();
        Presented.Remove(key);
        if (!ByView.TryGetValue(key, out var holder))
            return;
        holder.Dispose();
        ByView.Remove(key);
        try
        {
            view.ResourceUrl = string.Empty;
        }
        catch
        {
            /* ok */
        }
    }
}