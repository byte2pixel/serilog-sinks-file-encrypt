using System.IO.Abstractions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Spectre.Console;

namespace Serilog.Sinks.File.Encrypt.Cli.Infrastructure;

/// <summary>
/// Contains extension methods for IServiceCollection
/// </summary>
public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Adds the CLI services to the service collection
    /// </summary>
    /// <param name="services">The service collection</param>
    /// <param name="fileSystem">Optional file system implementation. If null, uses the real file system.</param>
    /// <returns>The updated service collection</returns>
    public static IServiceCollection AddCliServices(
        this IServiceCollection services,
        IFileSystem? fileSystem = null
    )
    {
        fileSystem ??= new FileSystem();
        services.TryAddSingleton(fileSystem);
        services.TryAddTransient<IInputResolver, InputResolver>();
        services.TryAddTransient<IOutputResolver, OutputResolver>();
        services.TryAddSingleton(AnsiConsole.Console);
        services.TryAddSingleton<IConsoleWriter, ConsoleWriter>();
        services.TryAddSingleton<IPassphraseResolver, PassphraseResolver>();
        services.TryAddSingleton<IKeyFileWriter, KeyFileWriter>();
        services.TryAddSingleton<IDecryptReporter, DecryptReporter>();
        services.TryAddSingleton<IAlgorithmSupport, AlgorithmSupport>();
        return services;
    }
}
