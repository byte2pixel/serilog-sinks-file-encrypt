using NSubstitute.ReturnsExtensions;
using Serilog.Sinks.File.Encrypt.Models;
using Spectre.Console;

namespace Serilog.Sinks.File.Encrypt.Cli.Tests;

public class GenerateCommandTests : CommandTestBase
{
    private const string TestPassphrase = "test-passphrase";

    private readonly IPassphraseResolver _passphraseResolver =
        Substitute.For<IPassphraseResolver>();

    public GenerateCommandTests()
    {
        // Default: behave as if a passphrase source resolved successfully
        _passphraseResolver
            .Resolve(Arg.Any<string?>(), Arg.Any<string?>(), Arg.Any<bool>())
            .Returns(TestPassphrase);
    }

    private GenerateCommand GetSut(
        IFileSystem? fileSystem = null,
        IKeyFileWriter? keyFileWriter = null,
        IAlgorithmSupport? algorithmSupport = null
    )
    {
        IFileSystem fs = fileSystem ?? FileSystem;
        return new GenerateCommand(
            Writer,
            fs,
            _passphraseResolver,
            keyFileWriter ?? new KeyFileWriter(fs, Writer),
            algorithmSupport ?? new AlgorithmSupport()
        );
    }

    [Fact]
    public void Execute_WithKeySizeOnly_GeneratesEncryptedRsaPemKeyPair()
    {
        // Arrange — --key-size without --algorithm keeps meaning RSA, as before --algorithm existed
        GenerateCommand command = GetSut();
        string outputPath = Path.Join("test-keys");
        GenerateCommand.Settings settings = new() { OutputPath = outputPath, KeySize = 2048 };

        // Act
        int result = command.Execute(
            new CommandContext(Arguments, Remaining, "generate", null),
            settings,
            CancellationToken.None
        );

        // Assert
        result.ShouldBe(0); // Success

        FileSystem.Directory.Exists(outputPath).ShouldBeTrue();

        string privateKeyPath = Path.Join(outputPath, "private_key.pem");
        FileSystem.File.Exists(privateKeyPath).ShouldBeTrue();
        string privateKey = FileSystem.File.ReadAllText(privateKeyPath);
        privateKey.ShouldContain("-----BEGIN ENCRYPTED PRIVATE KEY-----");

        string publicKeyPath = Path.Join(outputPath, "public_key.pem");
        FileSystem.File.Exists(publicKeyPath).ShouldBeTrue();
        string publicKey = FileSystem.File.ReadAllText(publicKeyPath);
        publicKey.ShouldContain("-----BEGIN RSA PUBLIC KEY-----");
        publicKey.ShouldNotContain("PRIVATE");

        // Round trip: the encrypted key imports with the passphrase
        using var rsa = RSA.Create();
        Should.NotThrow(() => rsa.ImportFromEncryptedPem(privateKey, TestPassphrase));

        TestConsole.Output.ShouldContain("Successfully generated RSA key pair!");
        TestConsole.Output.ShouldContain("passphrase-encrypted");
        TestConsole.Output.ShouldContain("Keep your private key secure");
    }

    [Fact]
    public void Execute_NoPassphraseSourceNonInteractive_FailsWithUsageError()
    {
        // Arrange — resolver finds nothing and cannot prompt
        _passphraseResolver
            .Resolve(Arg.Any<string?>(), Arg.Any<string?>(), Arg.Any<bool>())
            .ReturnsNull();
        GenerateCommand command = GetSut();
        GenerateCommand.Settings settings = new() { OutputPath = "keys", Algorithm = "rsa" };

        // Act
        int result = command.Execute(
            new CommandContext(Arguments, Remaining, "generate", null),
            settings,
            CancellationToken.None
        );

        // Assert
        result.ShouldBe(ExitCodes.UsageError);
        TestConsole.Output.ShouldContain("No passphrase source available");
        TestConsole.Output.ShouldContain("--plaintext");
        FileSystem.AllFiles.ShouldBeEmpty();
    }

    [Fact]
    public void Execute_PassphraseSourceFails_FailsWithUsageError()
    {
        // Arrange — e.g. --passphrase-env points at an unset variable
        _passphraseResolver
            .Resolve(Arg.Any<string?>(), Arg.Any<string?>(), Arg.Any<bool>())
            .Returns(_ =>
                throw new PassphraseResolutionException(
                    "Environment variable 'MISSING' is not set or empty."
                )
            );
        GenerateCommand command = GetSut();
        GenerateCommand.Settings settings = new()
        {
            OutputPath = "keys",
            Algorithm = "rsa",
            PassphraseEnv = "MISSING",
        };

        // Act
        int result = command.Execute(
            new CommandContext(Arguments, Remaining, "generate", null),
            settings,
            CancellationToken.None
        );

        // Assert
        result.ShouldBe(ExitCodes.UsageError);
        TestConsole.Output.ShouldContain("'MISSING' is not set or empty");
    }

    [Fact]
    public void Execute_WithPlaintext_SkipsPassphraseResolution()
    {
        // Arrange
        GenerateCommand command = GetSut();
        string outputPath = Path.Join("test-keys");
        GenerateCommand.Settings settings = new()
        {
            OutputPath = outputPath,
            KeySize = 2048,
            Plaintext = true,
        };

        // Act
        int result = command.Execute(
            new CommandContext(Arguments, Remaining, "generate", null),
            settings,
            CancellationToken.None
        );

        // Assert
        result.ShouldBe(0);
        _passphraseResolver
            .DidNotReceive()
            .Resolve(Arg.Any<string?>(), Arg.Any<string?>(), Arg.Any<bool>());
        string privateKey = FileSystem.File.ReadAllText(Path.Join(outputPath, "private_key.pem"));
        privateKey.ShouldContain("-----BEGIN RSA PRIVATE KEY-----");
        TestConsole.Output.ShouldContain("NOT passphrase-protected");
    }

    [Fact]
    public void Settings_XmlWithoutPlaintext_FailsValidation()
    {
        GenerateCommand.Settings settings = new() { OutputPath = "keys", Format = KeyFormat.Xml };

        ValidationResult result = settings.Validate();

        result.Successful.ShouldBeFalse();
        result.Message.ShouldNotBeNull();
        result.Message.ShouldContain("--plaintext");
    }

    [Fact]
    public void Settings_PlaintextWithPassphraseSource_FailsValidation()
    {
        GenerateCommand.Settings settings = new()
        {
            OutputPath = "keys",
            Plaintext = true,
            PassphraseEnv = "SOME_VAR",
        };

        ValidationResult result = settings.Validate();

        result.Successful.ShouldBeFalse();
    }

    [Fact]
    public void Execute_ExistingKeyFilesWithoutForce_RefusesAndExitsUsageError()
    {
        // Arrange — a private key already exists at the target path
        string outputPath = Path.Join("test-keys");
        string privateKeyPath = Path.Join(outputPath, "private_key.pem");
        const string ExistingKey = "irreplaceable key material";
        FileSystem.AddFile(privateKeyPath, new MockFileData(ExistingKey));
        GenerateCommand command = GetSut();
        GenerateCommand.Settings settings = new() { OutputPath = outputPath, Algorithm = "rsa" };

        // Act
        int result = command.Execute(
            new CommandContext(Arguments, Remaining, "generate", null),
            settings,
            CancellationToken.None
        );

        // Assert — refused, existing key untouched
        result.ShouldBe(ExitCodes.UsageError);
        FileSystem.File.ReadAllText(privateKeyPath).ShouldBe(ExistingKey);
        TestConsole.Output.ShouldContain("key file(s) already exist");
        TestConsole.Output.ShouldContain("--force");
        TestConsole.Output.ShouldNotContain("Successfully generated");
    }

    [Fact]
    public void Execute_ExistingKeyFilesWithForce_Overwrites()
    {
        // Arrange
        string outputPath = Path.Join("test-keys");
        string privateKeyPath = Path.Join(outputPath, "private_key.pem");
        FileSystem.AddFile(privateKeyPath, new MockFileData("old key"));
        GenerateCommand command = GetSut();
        GenerateCommand.Settings settings = new()
        {
            OutputPath = outputPath,
            Algorithm = "rsa",
            Force = true,
        };

        // Act
        int result = command.Execute(
            new CommandContext(Arguments, Remaining, "generate", null),
            settings,
            CancellationToken.None
        );

        // Assert
        result.ShouldBe(0);
        FileSystem
            .File.ReadAllText(privateKeyPath)
            .ShouldContain("-----BEGIN ENCRYPTED PRIVATE KEY-----");
        TestConsole.Output.ShouldContain("Successfully generated RSA key pair!");
    }

    [Fact]
    public void Execute_WithXmlFormatAndPlaintext_GeneratesKeyPairSuccessfully()
    {
        // Arrange
        GenerateCommand command = GetSut();
        string outputPath = Path.Join("test-keys");
        GenerateCommand.Settings settings = new()
        {
            OutputPath = outputPath,
            KeySize = 2048,
            Format = KeyFormat.Xml,
            Plaintext = true,
        };

        // Act
        int result = command.Execute(
            new CommandContext(Arguments, Remaining, "generate", null),
            settings,
            CancellationToken.None
        );

        // Assert
        result.ShouldBe(0); // Success

        string privateKeyPath = Path.Join(outputPath, "private_key.xml");
        FileSystem.File.Exists(privateKeyPath).ShouldBeTrue();
        string privateKey = FileSystem.File.ReadAllText(privateKeyPath);
        privateKey.ShouldContain("<RSAKeyValue>");
        privateKey.ShouldContain("<D>"); // Private key should contain private parameters

        string publicKeyPath = Path.Join(outputPath, "public_key.xml");
        FileSystem.File.Exists(publicKeyPath).ShouldBeTrue();
        string publicKey = FileSystem.File.ReadAllText(publicKeyPath);
        publicKey.ShouldContain("<RSAKeyValue>");
        publicKey.ShouldNotContain("<D>"); // Public key should not contain private parameters

        TestConsole.Output.ShouldContain("Successfully generated RSA key pair!");
    }

    [Fact]
    public void Execute_WithPemFormatAndPlaintext_GeneratesUnencryptedPemKeyPair()
    {
        // Arrange
        GenerateCommand command = GetSut();
        string outputPath = Path.Join("test-keys");
        GenerateCommand.Settings settings = new()
        {
            OutputPath = outputPath,
            KeySize = 2048,
            Format = KeyFormat.Pem,
            Plaintext = true,
        };

        // Act
        int result = command.Execute(
            new CommandContext(Arguments, Remaining, "generate", null),
            settings,
            CancellationToken.None
        );

        // Assert
        result.ShouldBe(0); // Success

        string privateKey = FileSystem.File.ReadAllText(Path.Join(outputPath, "private_key.pem"));
        privateKey.ShouldContain("-----BEGIN RSA PRIVATE KEY-----");

        string publicKey = FileSystem.File.ReadAllText(Path.Join(outputPath, "public_key.pem"));
        publicKey.ShouldContain("-----BEGIN RSA PUBLIC KEY-----");
        publicKey.ShouldNotContain("PRIVATE");
    }

    [Fact]
    public void Execute_WhenDirectoryCreationFails_ReturnsErrorAndDisplaysMessage()
    {
        // Arrange
        string outputPath = Path.Join("protected-directory");

        // Use NSubstitute to create a mock that throws UnauthorizedAccessException
        IFileSystem mockFs = Substitute.For<IFileSystem>();
        mockFs.Directory.Exists(Arg.Any<string>()).Returns(false);
        mockFs
            .Directory.When(d => d.CreateDirectory(Arg.Any<string>()))
            .Do(_ => throw new UnauthorizedAccessException("Access denied to create directory"));

        GenerateCommand command = GetSut(mockFs);
        GenerateCommand.Settings settings = new() { OutputPath = outputPath, KeySize = 2048 };

        // Act
        int result = command.Execute(
            new CommandContext(Arguments, Remaining, "generate", null),
            settings,
            CancellationToken.None
        );

        // Assert
        result.ShouldBe(1); // Error
        TestConsole.Output.ShouldContain("Access denied to output path:");
        TestConsole.Output.ShouldContain("Access denied to create directory");
    }

    [Fact]
    public void Execute_WhenWritingPrivateKeyFails_ReturnsErrorAndDisplaysMessage()
    {
        // Arrange — the key file writer fails regardless of OS-specific write plumbing
        string outputPath = Path.Join("test-keys");
        IKeyFileWriter failingWriter = Substitute.For<IKeyFileWriter>();
        failingWriter
            .When(w => w.WritePrivateKey(Arg.Any<string>(), Arg.Any<string>()))
            .Do(_ => throw new IOException("Disk full or write error"));

        GenerateCommand command = GetSut(keyFileWriter: failingWriter);
        GenerateCommand.Settings settings = new() { OutputPath = outputPath, KeySize = 2048 };

        // Act
        int result = command.Execute(
            new CommandContext(Arguments, Remaining, "generate", null),
            settings,
            CancellationToken.None
        );

        // Assert
        result.ShouldBe(1); // Error
        TestConsole.Output.ShouldContain("Error writing key files:");
        TestConsole.Output.ShouldContain("Disk full or write error");
    }

    [Fact]
    public void Execute_WhenInvalidKeySizeProvided_ReturnsErrorAndDisplaysMessage()
    {
        // Arrange
        string outputPath = Path.Join("test-keys");

        // Use a real file system but an invalid key size that will cause CryptographicException
        GenerateCommand command = GetSut();
        GenerateCommand.Settings settings = new()
        {
            OutputPath = outputPath,
            KeySize = 123, // Invalid key size - RSA requires specific sizes
        };

        // Act
        int result = command.Execute(
            new CommandContext(Arguments, Remaining, "generate", null),
            settings,
            CancellationToken.None
        );

        // Assert
        result.ShouldBe(1); // Error
        TestConsole.Output.ShouldContain("Error generating RSA key pair:");
    }

    [Fact]
    public void Execute_OutputPathWithMarkupCharacters_RendersLiterallyWithoutThrowing()
    {
        // Regression guard: markup characters in the output path must not break the
        // success/permission messages (interpolation holes are escaped by the writer).
        string outputPath = Path.Join("keys[prod]");
        GenerateCommand command = GetSut();
        GenerateCommand.Settings settings = new() { OutputPath = outputPath, KeySize = 2048 };

        // Act
        int result = command.Execute(
            new CommandContext(Arguments, Remaining, "generate", null),
            settings,
            CancellationToken.None
        );

        // Assert
        result.ShouldBe(0);
        FileSystem.File.Exists(Path.Join(outputPath, "private_key.pem")).ShouldBeTrue();
        TestConsole.Output.ShouldContain("keys[prod]");
    }

    [Fact]
    public void Execute_CreatesDirectoryWhenItDoesNotExist()
    {
        // Arrange
        string outputPath = Path.Join("new-test-keys");

        GenerateCommand command = GetSut();
        GenerateCommand.Settings settings = new() { OutputPath = outputPath, KeySize = 2048 };

        FileSystem.Directory.Exists(outputPath).ShouldBeFalse();

        // Act
        int result = command.Execute(
            new CommandContext(Arguments, Remaining, "generate", null),
            settings,
            CancellationToken.None
        );

        // Assert
        result.ShouldBe(0);
        FileSystem.Directory.Exists(outputPath).ShouldBeTrue();
        TestConsole.Output.ShouldContain("Created directory:");
        TestConsole.Output.ShouldContain(outputPath);
    }

    // Post-quantum key generation. Source: issue #141 CLI support: generate --algorithm rsa |
    // ml-kem-768 | ml-kem-1024 | ml-kem-768-p256; PQC keys are PEM only, passphrase-encrypted by
    // default; the default is the recommended hybrid suite.

    [Theory]
    [InlineData("ml-kem-768", KeyAlgorithm.MLKem768, 1, "ML-KEM-768")]
    [InlineData("ml-kem-1024", KeyAlgorithm.MLKem1024, 1, "ML-KEM-1024")]
    [InlineData(
        "ml-kem-768-p256",
        KeyAlgorithm.MLKem768WithECDiffieHellmanP256,
        2,
        "hybrid ML-KEM-768 + P-256"
    )]
    public void Execute_PqcAlgorithm_WritesEncryptedPemKeyPairOfThatAlgorithm(
        string name,
        KeyAlgorithm expected,
        int blocks,
        string displayName
    )
    {
        Pqc.RequireOrSkip(expected);
        GenerateCommand command = GetSut();
        GenerateCommand.Settings settings = new() { OutputPath = "keys", Algorithm = name };

        int result = command.Execute(
            new CommandContext(Arguments, Remaining, "generate", null),
            settings,
            CancellationToken.None
        );

        result.ShouldBe(ExitCodes.Success);
        string privateKey = FileSystem.File.ReadAllText(Path.Join("keys", "private_key.pem"));
        string publicKey = FileSystem.File.ReadAllText(Path.Join("keys", "public_key.pem"));
        CountOf(privateKey, "-----BEGIN ENCRYPTED PRIVATE KEY-----").ShouldBe(blocks);
        CountOf(publicKey, "-----BEGIN PUBLIC KEY-----").ShouldBe(blocks);
        publicKey.ShouldNotContain("PRIVATE");
        FileSystem.File.Exists(Path.Join("keys", "private_key.xml")).ShouldBeFalse();
        EncryptionKey.FromPem(publicKey).Algorithm.ShouldBe(expected);
        Should.NotThrow(() =>
        {
            using Decrypt.LocalKeyProvider provider = new("", privateKey, TestPassphrase);
        });
        TestConsole.Output.ShouldContain($"Successfully generated {displayName} key pair!");
        TestConsole.Output.ShouldContain("passphrase-encrypted");
    }

    [Fact]
    public void Execute_NoAlgorithmOrRsaOption_GeneratesHybridKey()
    {
        // The captain's plan answer: with no --algorithm, generate the recommended hybrid suite.
        Pqc.RequireOrSkip(KeyAlgorithm.MLKem768WithECDiffieHellmanP256);
        GenerateCommand command = GetSut();
        GenerateCommand.Settings settings = new() { OutputPath = "keys" };

        int result = command.Execute(
            new CommandContext(Arguments, Remaining, "generate", null),
            settings,
            CancellationToken.None
        );

        result.ShouldBe(ExitCodes.Success);
        string publicKey = FileSystem.File.ReadAllText(Path.Join("keys", "public_key.pem"));
        EncryptionKey
            .FromPem(publicKey)
            .Algorithm.ShouldBe(KeyAlgorithm.MLKem768WithECDiffieHellmanP256);
    }

    [Fact]
    public void Execute_PqcAlgorithm_WritesPrivateKeyThroughOwnerOnlyWriter()
    {
        Pqc.RequireOrSkip(KeyAlgorithm.MLKem768);
        IKeyFileWriter keyFileWriter = Substitute.For<IKeyFileWriter>();
        GenerateCommand command = GetSut(keyFileWriter: keyFileWriter);
        GenerateCommand.Settings settings = new() { OutputPath = "keys", Algorithm = "ml-kem-768" };

        int result = command.Execute(
            new CommandContext(Arguments, Remaining, "generate", null),
            settings,
            CancellationToken.None
        );

        result.ShouldBe(ExitCodes.Success);
        keyFileWriter
            .Received(1)
            .WritePrivateKey(
                Path.Join("keys", "private_key.pem"),
                Arg.Is<string>(key => key.Contains("ENCRYPTED PRIVATE KEY"))
            );
        keyFileWriter
            .Received(1)
            .WritePublicKey(
                Path.Join("keys", "public_key.pem"),
                Arg.Is<string>(key => !key.Contains("PRIVATE"))
            );
    }

    [Theory]
    [InlineData("ml-kem-768")]
    [InlineData("ml-kem-1024")]
    [InlineData("ml-kem-768-p256")]
    public void Execute_PqcOnPlatformWithoutMLKem_ExitsRuntimeFailureNamingRequirement(string name)
    {
        IAlgorithmSupport noMLKem = Substitute.For<IAlgorithmSupport>();
        noMLKem.IsSupported(KeyAlgorithm.Rsa).Returns(true);
        GenerateCommand command = GetSut(algorithmSupport: noMLKem);
        GenerateCommand.Settings settings = new() { OutputPath = "keys", Algorithm = name };

        int result = command.Execute(
            new CommandContext(Arguments, Remaining, "generate", null),
            settings,
            CancellationToken.None
        );

        result.ShouldBe(ExitCodes.RuntimeFailure);
        string output = System.Text.RegularExpressions.Regex.Replace(
            TestConsole.Output,
            @"\s+",
            " "
        );
        output.ShouldContain("not supported on this platform");
        output.ShouldContain("OpenSSL 3.5");
        output.ShouldContain("Windows 11 24H2");
        output.ShouldContain("Windows Server 2025");
        output.ShouldContain("macOS");
        output.ShouldContain("--algorithm rsa");
        FileSystem.AllFiles.ShouldBeEmpty();
        _passphraseResolver
            .DidNotReceive()
            .Resolve(Arg.Any<string?>(), Arg.Any<string?>(), Arg.Any<bool>());
    }

    [Fact]
    public void Execute_RsaOnPlatformWithoutMLKem_StillGenerates()
    {
        IAlgorithmSupport noMLKem = Substitute.For<IAlgorithmSupport>();
        noMLKem.IsSupported(KeyAlgorithm.Rsa).Returns(true);
        GenerateCommand command = GetSut(algorithmSupport: noMLKem);
        GenerateCommand.Settings settings = new()
        {
            OutputPath = "keys",
            Algorithm = "rsa",
            Plaintext = true,
        };

        int result = command.Execute(
            new CommandContext(Arguments, Remaining, "generate", null),
            settings,
            CancellationToken.None
        );

        result.ShouldBe(ExitCodes.Success);
        FileSystem
            .File.ReadAllText(Path.Join("keys", "private_key.pem"))
            .ShouldContain("-----BEGIN RSA PRIVATE KEY-----");
    }

    [Theory]
    [InlineData("ml-kem-768")]
    [InlineData("ml-kem-768-p256")]
    public void Settings_KeySizeWithPqcAlgorithm_FailsValidation(string name)
    {
        GenerateCommand.Settings settings = new()
        {
            OutputPath = "keys",
            Algorithm = name,
            KeySize = 4096,
        };

        ValidationResult result = settings.Validate();

        result.Successful.ShouldBeFalse();
        result.Message.ShouldNotBeNull();
        result.Message.ShouldContain("--key-size applies to RSA keys only");
    }

    [Fact]
    public void Settings_XmlWithPqcAlgorithm_FailsValidation()
    {
        GenerateCommand.Settings settings = new()
        {
            OutputPath = "keys",
            Algorithm = "ml-kem-1024",
            Format = KeyFormat.Xml,
            Plaintext = true,
        };

        ValidationResult result = settings.Validate();

        result.Successful.ShouldBeFalse();
        result.Message.ShouldNotBeNull();
        result.Message.ShouldContain("PEM only");
    }

    [Fact]
    public void Settings_UnknownAlgorithm_FailsValidationListingTheNames()
    {
        GenerateCommand.Settings settings = new() { OutputPath = "keys", Algorithm = "ml-kem-512" };

        ValidationResult result = settings.Validate();

        result.Successful.ShouldBeFalse();
        result.Message.ShouldNotBeNull();
        result.Message.ShouldContain("rsa, ml-kem-768, ml-kem-1024, ml-kem-768-p256");
    }

    [Fact]
    public void Execute_XmlFormatWithoutAlgorithm_StillGeneratesRsaXml()
    {
        // An existing command line (generate -f Xml --plaintext) keeps writing a legacy RSA Xml key.
        GenerateCommand command = GetSut();
        GenerateCommand.Settings settings = new()
        {
            OutputPath = "keys",
            Format = KeyFormat.Xml,
            Plaintext = true,
        };

        int result = command.Execute(
            new CommandContext(Arguments, Remaining, "generate", null),
            settings,
            CancellationToken.None
        );

        result.ShouldBe(ExitCodes.Success);
        FileSystem
            .File.ReadAllText(Path.Join("keys", "private_key.xml"))
            .ShouldStartWith("<RSAKeyValue>");
    }

    private static int CountOf(string text, string marker) =>
        text.Split(marker, StringSplitOptions.None).Length - 1;
}
