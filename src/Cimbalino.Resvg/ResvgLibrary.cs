using Cimbalino.Resvg.Interop;

namespace Cimbalino.Resvg;

/// <summary>Information about the native library.</summary>
public static class ResvgLibrary
{
    /// <summary>Gets the version of the native Cimbalino.Resvg wrapper library.</summary>
    public static unsafe string Version
    {
        get
        {
            Native.EnsureLoaded();
            return Native.ReadStaticString(NativeMethods.Version());
        }
    }

    /// <summary>Gets the version of resvg the native library was built with.</summary>
    public static unsafe string ResvgVersion
    {
        get
        {
            Native.EnsureLoaded();
            return Native.ReadStaticString(NativeMethods.ResvgVersion());
        }
    }
}
