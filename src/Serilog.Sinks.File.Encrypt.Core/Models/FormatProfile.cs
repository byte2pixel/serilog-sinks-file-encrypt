using Serilog.Sinks.File.Encrypt.KeyProtection;

namespace Serilog.Sinks.File.Encrypt.Models;

/// <summary>
/// The per-version rules of the on-disk format: whether frames bind associated data, whether the
/// session can end with a seal, and which key-protection suite opens the session header. Every
/// version-dependent decision reads from the profile, so a new version adds one profile here
/// instead of new version comparisons at each call site.
/// </summary>
internal sealed class FormatProfile
{
    /// <summary>
    /// v1: AES-GCM frames with no associated data and no seal record.
    /// </summary>
    public static readonly FormatProfile V1 = new(
        bindsAssociatedData: false,
        hasSeal: false,
        RsaOaepKeyReader.Instance
    );

    /// <summary>
    /// v2: frames bind the header hash, frame sequence and frame type, and the session can end with a seal.
    /// </summary>
    public static readonly FormatProfile V2 = new(
        bindsAssociatedData: true,
        hasSeal: true,
        RsaOaepKeyReader.Instance
    );

    /// <summary>
    /// v3: v2's frames and seal behind an ML-KEM key-protection header.
    /// </summary>
    public static readonly FormatProfile V3 = new(
        bindsAssociatedData: true,
        hasSeal: true,
        MLKemKeyReader.Instance
    );

    private FormatProfile(
        bool bindsAssociatedData,
        bool hasSeal,
        IKeyProtectionReader keyProtection
    )
    {
        BindsAssociatedData = bindsAssociatedData;
        HasSeal = hasSeal;
        KeyProtection = keyProtection;
    }

    /// <summary>
    /// Whether each frame's AES-GCM associated data is reconstructed from the session header hash,
    /// the frame sequence and the frame type.
    /// </summary>
    public bool BindsAssociatedData { get; }

    /// <summary>
    /// Whether the session can end with an authenticated end-of-log seal record.
    /// </summary>
    public bool HasSeal { get; }

    /// <summary>
    /// The suite that reads and unwraps this version's session header body.
    /// </summary>
    public IKeyProtectionReader KeyProtection { get; }

    /// <summary>
    /// Returns the profile for <paramref name="version"/>, or <c>null</c> when no profile exists for it.
    /// </summary>
    public static FormatProfile? TryFor(byte version) =>
        version switch
        {
            EncryptionConstants.FormatVersionV1 => V1,
            EncryptionConstants.FormatVersionV2 => V2,
            EncryptionConstants.FormatVersionV3 => V3,
            _ => null,
        };

    /// <summary>
    /// Returns the profile for <paramref name="version"/>.
    /// </summary>
    /// <exception cref="NotSupportedException">Thrown when the version has no profile.</exception>
    public static FormatProfile For(byte version) =>
        TryFor(version)
        ?? throw new NotSupportedException($"Unsupported encryption version: {version}");
}
