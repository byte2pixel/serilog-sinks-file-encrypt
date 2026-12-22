using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace Serilog.Sinks.File.Encrypt.KeyProtection;

/// <summary>
/// Reads the v3 header written by <see cref="MLKemKeyWriter"/>, decapsulates the shared secret
/// through the KEM provider and checks the derived key check before any frame is touched.
/// </summary>
internal sealed class MLKemKeyReader : IKeyProtectionReader
{
    private static readonly UTF8Encoding _strictUtf8 = new(false, throwOnInvalidBytes: true);

    /// <summary>
    /// The shared reader. It holds no state, so one instance serves every session.
    /// </summary>
    internal static MLKemKeyReader Instance { get; } = new();

    private MLKemKeyReader() { }

    /// <inheritdoc />
    public async Task<OpenedSession> ReadSessionAsync(
        Stream input,
        IHeaderKeyProvider keys,
        CancellationToken cancellationToken = default
    )
    {
        // Everything read is also appended here: the header hash and the key schedule both need
        // the exact on-disk bytes.
        using MemoryStream body = new();

        ushort suiteId = BinaryPrimitives.ReadUInt16BigEndian(
            await ReadAsync(input, body, sizeof(ushort), cancellationToken)
        );
        if (suiteId == V3Layout.SuiteRsaOaepReserved)
        {
            throw new NotSupportedException(
                "v3 suite 0x0001 (RSA-OAEP) is reserved; RSA keys write the v2 format."
            );
        }

        MLKemSuite suite = MLKemSuite.TryFromId(suiteId)
            ?? throw new NotSupportedException(
                $"Unsupported v3 key-protection suite: 0x{suiteId:X4}."
            );

        int keyIdLength = (await ReadAsync(input, body, 1, cancellationToken))[0];
        byte[] keyIdBytes = await ReadAsync(input, body, keyIdLength, cancellationToken);
        string keyId;
        try
        {
            keyId = _strictUtf8.GetString(keyIdBytes);
        }
        catch (ArgumentException ex)
        {
            throw new InvalidDataException("The key id in the header is not valid UTF-8.", ex);
        }

        int extensionsLength = BinaryPrimitives.ReadUInt16BigEndian(
            await ReadAsync(input, body, sizeof(ushort), cancellationToken)
        );
        CheckExtensions(await ReadAsync(input, body, extensionsLength, cancellationToken));

        // The declared length is checked against the suite before it sizes any buffer, so a corrupt
        // or hostile header cannot choose how much memory the reader allocates.
        int encapsulationLength = BinaryPrimitives.ReadUInt16BigEndian(
            await ReadAsync(input, body, sizeof(ushort), cancellationToken)
        );
        if (encapsulationLength != suite.EncapsulationLength)
        {
            throw new InvalidDataException(
                $"Encapsulation length {encapsulationLength} does not match the {suite.EncapsulationLength} bytes that suite 0x{suiteId:X4} requires."
            );
        }

        byte[] encapsulation = await ReadAsync(input, body, encapsulationLength, cancellationToken);
        byte[] prefixHash = MLKemKeyWriter.HashPrefix(
            EncryptionConstants.FormatVersionV3,
            body.GetBuffer().AsSpan(0, (int)body.Length)
        );
        byte[] keyCheck = await ReadAsync(input, body, V3Layout.KeyCheckLength, cancellationToken);

        byte[] sharedSecret;
        try
        {
            sharedSecret = await keys.DecapsulateAsync(
                keyId,
                suite.Algorithm,
                encapsulation,
                cancellationToken
            );
        }
        // OpenSSL surfaces its own exception type that derives from CryptographicException; match both.
        catch (Exception ex)
            when (ex is CryptographicException
                || ex.GetType().Name.Contains("CryptographicException")
            )
        {
            throw new CryptographicException("ML-KEM decapsulation of header failed.", ex);
        }

        Span<byte> derived = stackalloc byte[V3Layout.DerivedLength];
        try
        {
            V3Layout.Derive(sharedSecret, prefixHash, derived);

            // ML-KEM decapsulation never fails on a wrong key (implicit rejection returns an
            // unrelated secret), so this comparison is the only point where a wrong key is
            // caught before frames; it is constant-time so it leaks nothing about the derived bytes.
            ReadOnlySpan<byte> expectedCheck = derived[
                (EncryptionConstants.SessionKeyLength + EncryptionConstants.NonceLength)..
            ];
            if (!CryptographicOperations.FixedTimeEquals(expectedCheck, keyCheck))
            {
                throw new CryptographicException(
                    "The ML-KEM key check failed: the key does not match this log, or the header was altered."
                );
            }

            byte[] aesKey = derived[..EncryptionConstants.SessionKeyLength].ToArray();
            byte[] nonce = derived
                .Slice(EncryptionConstants.SessionKeyLength, EncryptionConstants.NonceLength)
                .ToArray();
            return new OpenedSession(keyId, body.ToArray(), aesKey, nonce, suite.Algorithm);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(derived);
            CryptographicOperations.ZeroMemory(sharedSecret);
        }
    }

    private static async Task<byte[]> ReadAsync(
        Stream input,
        MemoryStream body,
        int count,
        CancellationToken cancellationToken
    )
    {
        byte[] buffer = new byte[count];
        await input.ReadExactlyAsync(buffer, cancellationToken);
        await body.WriteAsync(buffer, cancellationToken);
        return buffer;
    }

    /// <summary>
    /// Walks the extension TLVs: type(2) + length(2) + value. No extension is defined, so every
    /// non-critical one is skipped and any critical one means the writer needs a feature this
    /// reader lacks.
    /// </summary>
    private static void CheckExtensions(ReadOnlySpan<byte> extensions)
    {
        while (!extensions.IsEmpty)
        {
            if (extensions.Length < V3Layout.ExtensionHeaderLength)
            {
                throw new InvalidDataException("The header's extension list is truncated.");
            }

            ushort type = BinaryPrimitives.ReadUInt16BigEndian(extensions);
            int length = BinaryPrimitives.ReadUInt16BigEndian(extensions[sizeof(ushort)..]);
            if (extensions.Length < V3Layout.ExtensionHeaderLength + length)
            {
                throw new InvalidDataException("The header's extension list is truncated.");
            }

            if ((type & V3Layout.ExtensionCriticalBit) != 0)
            {
                throw new NotSupportedException(
                    $"The header carries critical extension 0x{type:X4}, which this reader does not support."
                );
            }

            extensions = extensions[(V3Layout.ExtensionHeaderLength + length)..];
        }
    }
}
