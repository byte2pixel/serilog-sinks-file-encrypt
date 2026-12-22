using Serilog.Sinks.File.Encrypt.KeyProtection;

namespace Serilog.Sinks.File.Encrypt.Tests.Mocks;

/// <summary>
/// Mock key-protection writer for session tests. It returns the key and nonce it was given, and a
/// header body made of both in plain bytes, so a test can assert exactly what the session step wrote
/// and returned.
/// </summary>
internal class MockKeyProtectionWriter(byte[] aesKey, byte[] nonce) : IKeyProtectionWriter
{
    public SessionKeyMaterial CreateSession()
    {
        byte[] headerBody = [.. aesKey, .. nonce];
        return new SessionKeyMaterial((byte[])aesKey.Clone(), (byte[])nonce.Clone(), headerBody);
    }
}
