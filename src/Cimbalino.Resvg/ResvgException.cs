namespace Cimbalino.Resvg;

/// <summary>Describes why a resvg operation failed.</summary>
public enum ResvgStatus
{
    /// <summary>The operation succeeded.</summary>
    Ok = 0,

    /// <summary>An argument was rejected by the native library.</summary>
    InvalidArgument = 1,

    /// <summary>The data is not a valid SVG or SVGZ document.</summary>
    ParseError = 2,

    /// <summary>The destination buffer is too small for the requested image.</summary>
    BufferTooSmall = 3,

    /// <summary>A file could not be read.</summary>
    IOError = 4,

    /// <summary>The object cannot be changed in its current state (for example, adding fonts to a font database that is already in use).</summary>
    InvalidState = 5,

    /// <summary>An unexpected internal error occurred in the native library.</summary>
    InternalError = 6,

    /// <summary>The native library could not be loaded or does not match this version of Cimbalino.Resvg.</summary>
    LibraryNotLoaded = 1000,
}

/// <summary>The exception thrown when resvg fails to load, parse or render a document.</summary>
public sealed class ResvgException : Exception
{
    /// <summary>Initializes a new instance of the <see cref="ResvgException"/> class.</summary>
    /// <param name="status">The failure reason.</param>
    /// <param name="message">The error message.</param>
    /// <param name="innerException">The exception that caused this one, if any.</param>
    public ResvgException(ResvgStatus status, string message, Exception? innerException = null)
        : base(message, innerException)
    {
        Status = status;
    }

    /// <summary>Gets the reason the operation failed.</summary>
    public ResvgStatus Status { get; }
}
