using Ovi.Cli;

using var cancel = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; cancel.Cancel(); };
return await OviCli.RunAsync(args, CliContext.Default(), cancel.Token);
