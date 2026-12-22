namespace Serilog.Sinks.File.Encrypt;

/// <summary>
/// The kind of RSA key text a string holds, judged from its markers alone. It parses nothing and
/// does not validate the key; the import path still does that.
/// </summary>
internal enum KeyTextKind
{
    /// <summary>The text has none of the recognized markers.</summary>
    Unknown,

    /// <summary>The legacy XML format (<c>RSAKeyValue</c>), public or private.</summary>
    Xml,

    /// <summary>A PKCS#1 public key (<c>BEGIN RSA PUBLIC KEY</c>).</summary>
    RsaPkcs1Public,

    /// <summary>A PKCS#1 private key (<c>BEGIN RSA PRIVATE KEY</c>).</summary>
    RsaPkcs1Private,

    /// <summary>A SubjectPublicKeyInfo public key (<c>BEGIN PUBLIC KEY</c>).</summary>
    SpkiPublic,

    /// <summary>An unencrypted PKCS#8 private key (<c>BEGIN PRIVATE KEY</c>).</summary>
    Pkcs8Private,

    /// <summary>A passphrase-encrypted PKCS#8 private key (<c>BEGIN ENCRYPTED PRIVATE KEY</c>).</summary>
    EncryptedPkcs8Private,
}

/// <summary>
/// Classifies RSA key text by its format markers. The import path does not use it yet:
/// <c>CryptographicUtils</c> still classifies key text on its own.
/// </summary>
internal static class KeyTextInspector
{
    /// <summary>
    /// Classifies <paramref name="keyText"/>. XML is recognized by a leading <c>&lt;</c>; PEM by its
    /// BEGIN line, anywhere in the text. The encrypted PKCS#8 marker is checked before the plain PKCS#8
    /// one, so an encrypted key is never read as an unencrypted one.
    /// </summary>
    /// <param name="keyText">The key text to classify.</param>
    /// <returns>The kind of key the markers describe, or <see cref="KeyTextKind.Unknown"/>.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="keyText"/> is null.</exception>
    public static KeyTextKind Classify(string keyText)
    {
        ArgumentNullException.ThrowIfNull(keyText);

        string text = keyText.TrimStart();
        if (text.StartsWith('<'))
        {
            return KeyTextKind.Xml;
        }

        if (text.Contains("-----BEGIN ENCRYPTED PRIVATE KEY-----", StringComparison.Ordinal))
        {
            return KeyTextKind.EncryptedPkcs8Private;
        }

        if (text.Contains("-----BEGIN RSA PRIVATE KEY-----", StringComparison.Ordinal))
        {
            return KeyTextKind.RsaPkcs1Private;
        }

        if (text.Contains("-----BEGIN RSA PUBLIC KEY-----", StringComparison.Ordinal))
        {
            return KeyTextKind.RsaPkcs1Public;
        }

        if (text.Contains("-----BEGIN PRIVATE KEY-----", StringComparison.Ordinal))
        {
            return KeyTextKind.Pkcs8Private;
        }

        if (text.Contains("-----BEGIN PUBLIC KEY-----", StringComparison.Ordinal))
        {
            return KeyTextKind.SpkiPublic;
        }

        return KeyTextKind.Unknown;
    }
}
