namespace Serilog.Sinks.File.Encrypt.KeyProtection;

/// <summary>
/// The secrets a key-protection suite creates for one session: the AES-GCM key and nonce that the
/// frames are encrypted with, and the header body that carries them to the reader.
/// </summary>
/// <param name="AesKey">The AES-GCM session key.</param>
/// <param name="Nonce">The initial AES-GCM nonce for the session's first frame.</param>
/// <param name="HeaderBody">Every header byte after the version byte, key id included; the suite owns its layout.</param>
internal sealed record SessionKeyMaterial(byte[] AesKey, byte[] Nonce, byte[] HeaderBody);
