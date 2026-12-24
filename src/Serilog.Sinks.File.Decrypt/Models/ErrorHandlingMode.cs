namespace Serilog.Sinks.File.Decrypt.Models;

/// <summary>
/// Defines how decryption errors should be handled during streaming decryption operations.
/// </summary>
public enum ErrorHandlingMode
{
    /// <summary>
    /// Skip corrupted sections silently and continue decryption (default).
    /// </summary>
    Skip = 0,

    /// <summary>
    /// Throw an exception and stop decryption immediately on the first error.
    /// </summary>
    /// <remarks>
    /// The type tells what stopped the reader: <see cref="System.Security.Cryptography.CryptographicException"/>
    /// for a wrong key or for altered or missing data, <see cref="InvalidDataException"/> or
    /// <see cref="EndOfStreamException"/> for bytes that do not follow the format,
    /// <see cref="NotSupportedException"/> for a format this version does not know, and
    /// <see cref="InvalidOperationException"/> when a session has no key or no key provider.
    /// </remarks>
    ThrowException = 1,
}
