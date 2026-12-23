# Contributing to Serilog.Sinks.File.Encrypt

First off, thank you for considering contributing to Serilog.Sinks.File.Encrypt! It's people like you that make this project better for everyone.

## Table of Contents

- [Code of Conduct](#code-of-conduct)
- [How Can I Contribute?](#how-can-i-contribute)
- [Getting Started](#getting-started)
- [Development Setup](#development-setup)
- [Building the Project](#building-the-project)
- [Running Tests](#running-tests)
- [Code Style](#code-style)
- [Submitting Changes](#submitting-changes)
- [Reporting Bugs](#reporting-bugs)
- [Suggesting Enhancements](#suggesting-enhancements)

## Code of Conduct

This project and everyone participating in it is governed by our [Code of Conduct](CODE_OF_CONDUCT.md). By participating, you are expected to uphold this code. Please report unacceptable behavior by opening an issue.

## How Can I Contribute?

### Reporting Bugs

Before creating bug reports, please check the existing issues to avoid duplicates. When you create a bug report, include as many details as possible:

- **Use a clear and descriptive title**
- **Describe the exact steps to reproduce the problem**
- **Provide specific examples** (code snippets, configuration files)
- **Describe the behavior you observed** and what you expected
- **Include your environment details** (.NET version, OS, package version)

### Suggesting Enhancements

Enhancement suggestions are tracked as GitHub issues. When creating an enhancement suggestion:

- **Use a clear and descriptive title**
- **Provide a detailed description** of the suggested enhancement
- **Explain why this enhancement would be useful**
- **List any alternative solutions** you've considered

### Pull Requests

We actively welcome your pull requests:

1. Fork the repo and create your branch from `main`
2. If you've added code, add tests
3. If you've changed APIs, update the documentation
4. Ensure the test suite passes
5. Make sure your code follows the existing style
6. Submit your pull request!

## Getting Started

### Prerequisites

- **.NET 10.0 SDK or later** - [Download](https://dotnet.microsoft.com/download)
- **Git** - [Download](https://git-scm.com/downloads)
- **Your favorite IDE**:
  - Visual Studio 2026 (18.0+)
  - JetBrains Rider
  - Visual Studio Code with C# extension

### Cloning the Repository

```bash
git clone https://github.com/byte2pixel/serilog-sinks-file-encrypt.git
cd serilog-sinks-file-encrypt
```

## Development Setup

### Restore Tools

This project uses [Cake](https://cakebuild.net/) for build automation and [Husky.NET](https://alirezanet.github.io/Husky.Net/) for git hooks:

```bash
dotnet tool restore
```

**This command will:**
- Install Cake for build automation
- Install CSharpier for code formatting
- Install Husky and set up git hooks for automatic code formatting
- Install other required tools (Make, etc.)

**After running this command:**
- Git hooks are automatically installed and active
- Pre-commit hook will format your code automatically before each commit
- No additional setup is required

### Development Workflow

Once you've run `dotnet tool restore`, your development workflow is:

1. **Make code changes** as usual in your IDE
2. **Build and test** your changes locally
3. **Stage your changes**: `git add .`
4. **Commit**: `git commit -m "Your message"`
   - The pre-commit hook will automatically format staged files with CSharpier
   - If formatting changes are made, you'll need to review and re-commit
5. **Push**: `git push` (build will run additional checks)

### Restore NuGet Packages

The build system will restore packages automatically, but you can do it manually:

```bash
dotnet restore
```

## Building the Project

### Using Cake (Recommended)

```bash
# Build the entire solution
dotnet make

# Build in Debug mode
dotnet make --configuration Debug

# Clean build artifacts
dotnet make clean
```

## Running Tests

### Run All Tests

```bash
# Using Cake (runs lint and build first, collects coverage by default)
dotnet make test

# Using .NET CLI
dotnet test
```

**Note**: The Cake build collects code coverage by default for CI but not locally. If you want to coverage collection:

```bash
dotnet make test --collect-coverage=true
```

### Running Benchmarks

```bash
cd examples/Example.Benchmarks
dotnet run -c Release
```

## Code Style

This project uses strict code formatting and quality rules to maintain consistency.

### EditorConfig

The project includes a comprehensive `.editorconfig` file that defines code style rules. Your IDE should automatically apply these rules. Key conventions:

- **C# Language Version**: 14 (latest)
- **Nullable Reference Types**: Enabled globally
- **Implicit Usings**: Enabled
- **Indentation**: 4 spaces (no tabs)
- **Line Endings**: your operating system's own in the working tree; git stores LF (`* text=auto` in `.gitattributes`)
- **Namespace Declarations**: File-scoped (C# 10+)
- **Using Directives**: Outside namespace, sorted with System first
- **Naming Conventions**:
  - Private fields: `_camelCase` (with underscore prefix)
  - Public members: `PascalCase`
  - Interfaces: `IPascalCase` (with I prefix)
  - Constants: `PascalCase`

### Code Formatting with CSharpier

The project uses [CSharpier](https://csharpier.com/) for automatic code formatting. Configuration is in `.csharpierrc.json`:

- Print width: 100 characters
- Tab width: 4 spaces
- End of line: `auto`, which keeps each file's own line endings

**Automated formatting via Git Hooks:**

This project uses [Husky.NET](https://alirezanet.github.io/Husky.Net/) to automatically format code before commits:

- ✅ **Pre-commit hook**: Formats all C# files with CSharpier before allowing commits
- ✅ **Automatic setup**: Installed when you run `dotnet tool restore`
- ✅ **Helpful messages**: Shows how to fix any issues if formatting fails

**If the pre-commit hook modifies files:**

The hook will format your staged files automatically. If changes are made:

```bash
# Review what was changed
git diff --staged

# If you're happy with the formatting, re-commit
git commit -m "Your message"

# Or if you want to see all changes (formatted + unformatted)
git status
git diff  # unstaged changes (if any)
```

**Manual formatting commands:**

```bash
# Install CSharpier globally (one-time setup - optional, local tool preferred)
dotnet tool install -g csharpier

# Check formatting
dotnet csharpier check .

# Format all code
dotnet csharpier format .

# Check formatting (done automatically during build)
dotnet make lint
```

**Skip pre-commit check (not recommended):**

```bash
git commit --no-verify -m "Your message"
```

**The build will fail if code is not formatted correctly.** The git hook catches formatting issues before you push, saving CI time.

### Code Quality with Roslynator

The project uses [Roslynator.Analyzers](https://github.com/dotnet/roslynator) for additional code quality checks. Key rules:

- Code simplification suggestions
- LINQ optimization hints
- Documentation comment validation
- Naming convention enforcement

Most analyzer warnings are suggestions. Address any warnings that appear during build.

### Coding Conventions

- **Public APIs**: All public members must have XML documentation with:
  - `<summary>` - Describes what the member does
  - `<param>` - Documents each parameter with constraints
  - `<returns>` - Describes return values
  - `<exception>` - Lists exceptions that can be thrown
  - `<example>` - Provides code examples (for classes)
  - `<remarks>` - Additional context (memory usage, thread-safety, performance)

- **Method Design**:
  - Keep methods focused and concise (single responsibility)
  - Prefer async/await for I/O operations
  - Use `ConfigureAwait(false)` in library code (not in tests)
  - Use pattern matching and modern C# features

- **Error Handling**:
  - Use guard clauses at method start
  - Use `ObjectDisposedException.ThrowIf()` for disposal checks
  - Use `ArgumentNullException.ThrowIfNull()` for null checks
  - Document all exceptions in XML comments

- **Memory Management**:
  - Dispose IDisposable resources properly
  - Use `using` statements or declarations
  - Consider memory usage in streaming scenarios
  - Document memory characteristics in `<remarks>`

### Example

Example of a well-documented method with XML comments:

```csharp
    /// <summary>
    /// Decrypts an encrypted log file from an input stream and writes the decrypted content to an output stream.
    /// </summary>
    /// <param name="inputStream">The input stream to decrypt.</param>
    /// <param name="outputStream">The output stream for plaintext.</param>
    /// <param name="options">Decryption options.</param>
    /// <param name="logger">Optional audit logger for decryption errors. If provided, decryption errors will be logged with details about the error and the position in the stream where it occurred.</param>
    /// <param name="cancellationToken">Cancellation token to cancel the decryption operation.</param>
    /// <returns>
    /// A <see cref="DecryptionResult"/> containing counts of decrypted sessions, messages, failures, and resync attempts.
    /// </returns>
    /// <example>
    /// <code>
    /// // Example of usage...
    /// </code>
    /// </example>
    public static async Task<DecryptionResult> DecryptLogFileAsync(
        Stream inputStream,
        Stream outputStream,
        DecryptionOptions options,
        ILogger? logger = null,
        CancellationToken cancellationToken = default
    )
    {
        // Implementation...
    }
```

## Submitting Changes

### Branch Naming

Use descriptive branch names:

- `feature/add-key-rotation` - New features
- `fix/handle-corrupted-headers` - Bug fixes
- `docs/improve-readme` - Documentation updates
- `test/add-cli-tests` - Test additions

### Commit Messages

Write clear commit messages:

```
Add support for 4096-bit RSA keys

- Update CryptographicUtils to accept key size parameter
- Add tests for different key sizes
- Update CLI tool to support --key-size option

Closes #123
```

**Format:**
- First line: Short summary (50 chars or less)
- Blank line
- Detailed description (wrap at 72 chars)
- Reference issues/PRs

### Pull Request Process

1. **Update documentation** if you've changed APIs or added features
2. **Add tests** for any new functionality
3. **Ensure CI passes** - all tests must pass and code must be formatted
4. **Request review** from maintainers
5. **Address feedback** promptly
6. **Linear history** - rebase/squash commits if necessary

### PR Checklist

- [ ] Code builds without errors or warnings
- [ ] All tests pass
- [ ] Code formatting is correct (`dotnet make lint` passes)
- [ ] New code has XML documentation
- [ ] Tests added for new functionality
- [ ] Breaking changes documented

## Project Structure

```
serilog-sinks-file-encrypt/
├── src/
│   ├── Serilog.Sinks.File.Encrypt/                   # Sink hook that writes encrypted logs
│   ├── Serilog.Sinks.File.Decrypt/                   # Decryption library
│   ├── Serilog.Sinks.File.Encrypt.Core/              # Shared cryptographic primitives
│   └── Serilog.Sinks.File.Encrypt.Cli/               # CLI tool
├── tests/
│   ├── Serilog.Sinks.File.Encrypt.Tests/             # Sink tests
│   ├── Serilog.Sinks.File.Decrypt.Tests/             # Decryption tests and frozen format fixtures
│   ├── Serilog.Sinks.File.Encrypt.Cli.Tests/         # CLI tests
│   └── Serilog.Sinks.File.Tests.Shared/              # Shared test helpers
├── examples/
│   ├── Example.Console/                              # Console example
│   ├── Example.WebApi/                               # ASP.NET Core Web API example
│   ├── Example.FileBasedApp/                         # Mixed-version decryption
│   ├── Example.PostQuantum/                          # Post-quantum file-based apps
│   └── Example.Benchmarks/                           # Performance benchmarks
├── docs/                                             # Format specification, guides, test plans
├── resources/
│   └── nuget/                                        # NuGet package documentation
├── build.cs                                          # Cake build script
└── global.json                                       # .NET SDK version
```

## Testing Guidelines

### Unit Tests

- Use **xUnit** for test framework
- Use **Shouldly** for assertions
- Test one concern per test method
- Use descriptive test names: `MethodName_Scenario_ExpectedBehavior`
- Arrange-Act-Assert pattern

### Integration Tests

- Place in `FileSinkIntegrationTests.cs`
- Clean up resources in `Dispose()`
- Use temporary directories for file operations
- Test realistic scenarios

### Example Test

```csharp
[Fact]
public async Task DecryptLogFileAsync_WithValidKey_ReturnsDecryptedContent()
{
    // Arrange
    const string testMessage = "Test log message";
    (string publicKey, string privateKey) = CryptographicUtils.GenerateRsaKeyPair();
    
    // Act
    // ... encryption and decryption logic
    
    // Assert
    result.ShouldBe(testMessage);
}
```

## Package Publishing

Package publishing is automated through GitHub Actions when a release is created:

1. Create a new release on GitHub
2. CI will build and publish to NuGet automatically
3. Version is determined by MinVer from git tags

Only maintainers can publish packages.

## Additional Resources

- [Serilog Documentation](https://github.com/serilog/serilog/wiki)
- [.NET Coding Conventions](https://learn.microsoft.com/en-us/dotnet/csharp/fundamentals/coding-style/coding-conventions)
- [Git Commit Best Practices](https://chris.beams.io/posts/git-commit/)

## Questions?

Feel free to open an issue with your question or reach out to the maintainers.

---

Thank you for contributing! 🎉

