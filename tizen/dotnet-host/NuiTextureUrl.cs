using System;
using System.Reflection;
using System.Runtime.InteropServices;
using Tizen.NUI;

namespace PcsxTizenTv;

/// <summary>Mantém <see cref="ImageUrl"/> (ou handle nativo) vivo enquanto a textura estiver ligada ao ImageView.</summary>
internal sealed class NuiTextureUrlLease : IDisposable
{
    internal ImageUrl? Managed;
    internal IntPtr NativePtr;
    internal string Url = "";

    public void Dispose()
    {
        try
        {
            Managed?.Dispose();
        }
        catch
        {
            /* ok */
        }

        Managed = null;
        if (NativePtr != IntPtr.Zero)
        {
            NuiTextureUrl.NativeDeleteUrl(new HandleRef(this, NativePtr));
            NativePtr = IntPtr.Zero;
        }

        Url = "";
    }
}

/// <summary>Gera URL estável para <see cref="Texture"/> (API9+ / libdali).</summary>
internal static class NuiTextureUrl
{
    // Mesmo .so usado pelo Tizen.NUI (NDalicPINVOKE.Lib).
    private const string DaliBindings = "libdali2-csharp-bindings.so";

    [DllImport(DaliBindings, EntryPoint = "CSharp_Dali_ImageUrl_New")]
    private static extern IntPtr NativeFromTexture(HandleRef texture, [MarshalAs(UnmanagedType.U1)] bool preMultiplied);

    [DllImport(DaliBindings, EntryPoint = "CSharp_Dali_ImageUrl_Get")]
    private static extern string NativeGetUrl(HandleRef url);

    [DllImport(DaliBindings, EntryPoint = "CSharp_Dali_delete_ImageUrl")]
    internal static extern void NativeDeleteUrl(HandleRef url);

    internal static NuiTextureUrlLease? TryCreate(Texture texture)
    {
        if (texture == null)
            return null;
        try
        {
            if (TryReflection(texture, out var reflected))
                return reflected;

            return TryPInvoke(texture);
        }
        catch (Exception ex)
        {
            HostDiag.FailOnce("texture-url", ex);
            return null;
        }
    }

    private static bool TryReflection(Texture texture, out NuiTextureUrlLease? lease)
    {
        lease = null;
        try
        {
            var t = texture.GetType();
            var mi = t.GetMethod("GenerateUrl", Type.EmptyTypes)
                     ?? t.GetMethod("GenerateUrl", new[] { typeof(bool) });
            if (mi == null)
                return false;

            var r = mi.GetParameters().Length == 0
                ? mi.Invoke(texture, null)
                : mi.Invoke(texture, new object[] { true });
            if (r is not ImageUrl iu)
                return false;

            var url = iu.ToString();
            if (string.IsNullOrEmpty(url))
                return false;

            lease = new NuiTextureUrlLease { Managed = iu, Url = url };
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static NuiTextureUrlLease? TryPInvoke(Texture texture)
    {
        IntPtr ptr;
        try
        {
            ptr = NativeFromTexture(GetTextureHandle(texture), true);
        }
        catch (DllNotFoundException ex)
        {
            HostDiag.FailOnce("texture-url", ex);
            return null;
        }
        catch (EntryPointNotFoundException ex)
        {
            HostDiag.FailOnce("texture-url", ex);
            return null;
        }

        if (ptr == IntPtr.Zero)
            return null;

        string url;
        try
        {
            url = NativeGetUrl(new HandleRef(null, ptr));
        }
        catch (Exception ex)
        {
            NativeDeleteUrl(new HandleRef(null, ptr));
            HostDiag.FailOnce("texture-url", ex);
            return null;
        }

        if (string.IsNullOrEmpty(url))
        {
            NativeDeleteUrl(new HandleRef(null, ptr));
            return null;
        }

        var lease = new NuiTextureUrlLease { Url = url };
        var wrapped = TryWrapNativeUrl(ptr);
        if (wrapped != null)
        {
            lease.Managed = wrapped;
            return lease;
        }

        lease.NativePtr = ptr;
        return lease;
    }

    private static ImageUrl? TryWrapNativeUrl(IntPtr ptr)
    {
        try
        {
            var urlType = typeof(Texture).Assembly.GetType("Tizen.NUI.ImageUrl");
            if (urlType == null)
                return null;
            foreach (var ctor in urlType.GetConstructors(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
            {
                var ps = ctor.GetParameters();
                if (ps.Length != 2 || ps[0].ParameterType != typeof(IntPtr) || ps[1].ParameterType != typeof(bool))
                    continue;
                if (ctor.Invoke(new object[] { ptr, true }) is ImageUrl iu)
                    return iu;
            }
        }
        catch
        {
            /* fallback: NativePtr lease */
        }

        return null;
    }

    private static HandleRef GetTextureHandle(Texture texture)
    {
        var prop = texture.GetType().GetProperty("SwigCPtr", BindingFlags.Instance | BindingFlags.NonPublic);
        if (prop?.GetValue(texture) is HandleRef hr)
            return hr;
        throw new InvalidOperationException("Texture SwigCPtr");
    }
}