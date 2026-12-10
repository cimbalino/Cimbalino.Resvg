using System.Runtime.InteropServices;

namespace Cimbalino.Resvg.Interop;

/// <summary>Loads and validates the native library, and turns status codes into exceptions.</summary>
internal static unsafe class Native
{
    private static readonly Lazy<Exception?> LoadError = new(CheckLibrary, LazyThreadSafetyMode.ExecutionAndPublication);

    /// <summary>Throws when the native library is missing or does not match this assembly.</summary>
    public static void EnsureLoaded()
    {
        if (LoadError.Value is { } error)
        {
            throw error;
        }
    }

    private static Exception? CheckLibrary()
    {
        uint abi;
        try
        {
            abi = NativeMethods.AbiVersion();
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            return new ResvgException(
                ResvgStatus.LibraryNotLoaded,
                $"The native library '{NativeMethods.LibraryName}' could not be loaded for {RuntimeInformation.RuntimeIdentifier}. " +
                "Make sure the Cimbalino.Resvg package's runtimes folder is deployed with the application.",
                ex);
        }

        if (abi != NativeMethods.ExpectedAbiVersion)
        {
            return new ResvgException(
                ResvgStatus.LibraryNotLoaded,
                $"The native library '{NativeMethods.LibraryName}' has ABI version {abi}, but this version of Cimbalino.Resvg requires {NativeMethods.ExpectedAbiVersion}. " +
                "Another copy of the library is probably being loaded.");
        }

        return null;
    }

    public static void Check(ResvgStatus status)
    {
        if (status != ResvgStatus.Ok)
        {
            throw CreateException(status);
        }
    }

    private static ResvgException CreateException(ResvgStatus status)
    {
        var message = Marshal.PtrToStringUTF8((nint)NativeMethods.LastErrorMessage());
        if (string.IsNullOrEmpty(message))
        {
            message = $"resvg operation failed with status {status}.";
        }

        return new ResvgException(status, message);
    }

    public static string ReadStaticString(byte* value) => Marshal.PtrToStringUTF8((nint)value) ?? string.Empty;
}
