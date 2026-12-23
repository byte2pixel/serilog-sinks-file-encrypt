using BenchmarkDotNet.Running;
using Example.Benchmarks.Encryption;
using Example.Benchmarks.Scenarios;
using Example.Benchmarks.Serilog;

Console.WriteLine("Serilog.Sinks.File.Encrypt Benchmarks");
Console.WriteLine("======================================");
Console.WriteLine();
Console.WriteLine("Select benchmark to run:");
Console.WriteLine("1. Encrypted Stream (Low-level)");
Console.WriteLine("2. Serilog File Sink Comparison");
Console.WriteLine("3. Web API Request Simulation");
Console.WriteLine("4. Background Worker Simulation");
Console.WriteLine("5. Session Establishment (RSA, ML-KEM and hybrid)");
Console.WriteLine("6. Run All Benchmarks");
Console.WriteLine("======================================");
Console.WriteLine("0. Exit");
Console.WriteLine();

// The selection can be passed as the first argument, so a run can be scripted: dotnet run -c Release -- 5
string? input = args.Length > 0 ? args[0] : PromptForSelection();

switch (input)
{
    case "1":
        BenchmarkRunner.Run<EncryptedLogStreamBenchmarks>();
        break;
    case "2":
        BenchmarkRunner.Run<SerilogFileSinkBenchmarks>();
        break;
    case "3":
        BenchmarkRunner.Run<WebApiRequestBenchmarks>();
        break;
    case "4":
        BenchmarkRunner.Run<BackgroundWorkerBenchmarks>();
        break;
    case "5":
        BenchmarkRunner.Run<SessionEstablishmentBenchmarks>();
        break;
    case "6":
        BenchmarkRunner.Run<EncryptedLogStreamBenchmarks>();
        BenchmarkRunner.Run<SerilogFileSinkBenchmarks>();
        BenchmarkRunner.Run<WebApiRequestBenchmarks>();
        BenchmarkRunner.Run<BackgroundWorkerBenchmarks>();
        BenchmarkRunner.Run<SessionEstablishmentBenchmarks>();
        break;
    case "0":
        Console.WriteLine("Exiting...");
        break;
    default:
        Console.WriteLine("Invalid selection. Exiting...");
        break;
}

static string? PromptForSelection()
{
    Console.Write("Enter selection: ");
    return Console.ReadLine();
}
