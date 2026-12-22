using System.Security.Cryptography;
using System.Text;

namespace Serilog.Sinks.File.Encrypt.KeyProtection;

/// <summary>
/// The ECDH half of a composite ML-KEM suite and the combiner that joins it to the ML-KEM half, as
/// draft-ietf-lamps-pq-composite-kem (revision 24) defines them. ECDH is turned into a KEM by sending
/// an ephemeral public key as its ciphertext, and both halves' secrets are hashed together:
/// <c>ss = SHA3-256(mlkemSS || tradSS || tradCT || tradPK || Label)</c>. A session therefore stays
/// confidential while either ML-KEM or the elliptic curve holds.
/// </summary>
/// <remarks>
/// Points are encoded uncompressed (<c>0x04 || X || Y</c>) without an ASN.1 wrapper, as the draft
/// requires, so <c>tradCT</c> and <c>tradPK</c> have a fixed length and the hash input is unambiguous.
/// </remarks>
internal sealed class CompositeKem
{
    /// <summary>
    /// The object identifier of the NIST P-256 curve (secp256r1, prime256v1).
    /// </summary>
    public const string P256CurveOid = "1.2.840.10045.3.1.7";

    /// <summary>
    /// MLKEM768-ECDH-P256-SHA3-256: ML-KEM-768 with ECDH on P-256.
    /// </summary>
    public static readonly CompositeKem MLKem768P256 = new(
        ECCurve.NamedCurves.nistP256,
        coordinateLength: 32,
        label: "MLKEM768-P256"
    );

    private readonly byte[] _label;

    private CompositeKem(ECCurve curve, int coordinateLength, string label)
    {
        Curve = curve;
        CoordinateLength = coordinateLength;
        _label = Encoding.ASCII.GetBytes(label);
    }

    /// <summary>The curve of the ECDH half.</summary>
    public ECCurve Curve { get; }

    /// <summary>The length of one coordinate in bytes.</summary>
    public int CoordinateLength { get; }

    /// <summary>The length of an uncompressed point: the <c>0x04</c> prefix and both coordinates.</summary>
    public int PointLength => 1 + (2 * CoordinateLength);

    /// <summary>
    /// The draft's <c>KemCombiner</c>: SHA-3-256 over the ML-KEM secret, the ECDH secret, the ephemeral
    /// point (the ECDH ciphertext), the recipient's point and the label, in that order.
    /// </summary>
    /// <param name="mlKemSharedSecret">The 32-byte ML-KEM shared secret.</param>
    /// <param name="ecdhSharedSecret">The ECDH shared secret Z (the x-coordinate of the shared point).</param>
    /// <param name="ephemeralPoint">The sender's ephemeral public point, uncompressed.</param>
    /// <param name="recipientPoint">The recipient's public point, uncompressed.</param>
    /// <param name="destination">Receives the 32-byte combined secret.</param>
    public void Combine(
        ReadOnlySpan<byte> mlKemSharedSecret,
        ReadOnlySpan<byte> ecdhSharedSecret,
        ReadOnlySpan<byte> ephemeralPoint,
        ReadOnlySpan<byte> recipientPoint,
        Span<byte> destination
    )
    {
        using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA3_256);
        hash.AppendData(mlKemSharedSecret);
        hash.AppendData(ecdhSharedSecret);
        hash.AppendData(ephemeralPoint);
        hash.AppendData(recipientPoint);
        hash.AppendData(_label);
        hash.GetHashAndReset(destination);
    }

    /// <summary>
    /// Encodes the public point of <paramref name="key"/> uncompressed.
    /// </summary>
    /// <exception cref="CryptographicException">Thrown when the key is not on this suite's curve.</exception>
    public byte[] ExportPoint(ECDiffieHellman key)
    {
        ECParameters parameters = key.ExportParameters(includePrivateParameters: false);
        byte[]? x = parameters.Q.X;
        byte[]? y = parameters.Q.Y;
        if (
            key.KeySize != CoordinateLength * 8
            || x is null
            || y is null
            || x.Length != CoordinateLength
            || y.Length != CoordinateLength
        )
        {
            throw new CryptographicException("The ECDH key is not on the curve this suite uses.");
        }

        byte[] point = new byte[PointLength];
        point[0] = 0x04;
        x.CopyTo(point, 1);
        y.CopyTo(point, 1 + CoordinateLength);
        return point;
    }

    /// <summary>
    /// Imports an uncompressed point as a public key on this suite's curve. The platform rejects a
    /// point that is not on the curve.
    /// </summary>
    /// <exception cref="CryptographicException">Thrown when the bytes are not a valid uncompressed point on the curve.</exception>
    public ECDiffieHellman ImportPoint(ReadOnlySpan<byte> point)
    {
        if (point.Length != PointLength || point[0] != 0x04)
        {
            throw new CryptographicException(
                "The ECDH half of the encapsulation is not an uncompressed elliptic curve point."
            );
        }

        ECParameters parameters = new()
        {
            Curve = Curve,
            Q = new ECPoint
            {
                X = point.Slice(1, CoordinateLength).ToArray(),
                Y = point.Slice(1 + CoordinateLength, CoordinateLength).ToArray(),
            },
        };

        try
        {
            return ECDiffieHellman.Create(parameters);
        }
        // Windows CNG reports a point that is not on the curve as PlatformNotSupportedException
        // ("curve or its parameters are not valid"), and OpenSSL throws its own type that derives
        // from CryptographicException; all of them mean the header carries an invalid point.
        catch (Exception ex)
            when (ex is CryptographicException or PlatformNotSupportedException
                || ex.GetType().Name.Contains("CryptographicException")
            )
        {
            throw new CryptographicException(
                "The ECDH half of the encapsulation is not a valid point on the suite's curve.",
                ex
            );
        }
    }
}
