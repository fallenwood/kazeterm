# Terminal benchmarks

Run the copied standalone terminal scrollback benchmarks from the repository root:

```powershell
dotnet run -c Release --project benchmarks/Kaze.Terminal.Benchmarks -- --filter '*TerminalScrollbackBenchmarks*'
dotnet run -c Release --project benchmarks/Kaze.Terminal.Benchmarks -- --memory
```

The timing benchmarks compare appending, random reads, and round-trip switching between ring and page scrollback for blank, plain, and styled output. They use BenchmarkDotNet's in-process toolchain, a 10,000-row history, 256 appended rows per invocation, and 4,096 random reads per invocation. The memory measurement reports median retained managed bytes at 1,000 and 10,000 rows; it includes the 24 active screen rows and excludes output payloads and setup.
