using System.Diagnostics;
using System.Text;

namespace TheBleedingDeacons.Intergroup.Link.UiTests.Driver;

/// <summary>Runs adb against one device, always named, never "whichever is connected".</summary>
public sealed class Adb(string serial)
{
	private static readonly TimeSpan Limit = TimeSpan.FromSeconds(60);

	public string Serial { get; } = serial;

	/// <summary>Run a command on the device. Throws with adb's own words when it fails.</summary>
	public string Shell(params string[] command) => Run(["shell", .. command]);

	public string Run(params string[] arguments)
	{
		var (exitCode, output, error) = Start(arguments);
		return exitCode == 0
			? output
			: throw new InvalidOperationException($"adb {string.Join(' ', arguments)} failed ({exitCode}): {error}{output}");
	}

	/// <summary>Run a command whose failure is an answer, such as "that file is not there".</summary>
	public (int ExitCode, string Output) Try(params string[] arguments)
	{
		var (exitCode, output, error) = Start(arguments);
		return (exitCode, output + error);
	}

	private (int ExitCode, string Output, string Error) Start(string[] arguments)
	{
		var start = new ProcessStartInfo("adb")
		{
			RedirectStandardOutput = true,
			RedirectStandardError = true,
			StandardOutputEncoding = Encoding.UTF8,
			UseShellExecute = false,
			CreateNoWindow = true,
		};
		foreach (var argument in (string[])["-s", Serial, .. arguments])
			start.ArgumentList.Add(argument);

		using var process = Process.Start(start) ?? throw new InvalidOperationException("adb did not start.");
		var output = process.StandardOutput.ReadToEndAsync();
		var error = process.StandardError.ReadToEndAsync();
		if (!process.WaitForExit(Limit))
		{
			process.Kill(entireProcessTree: true);
			throw new TimeoutException($"adb {string.Join(' ', arguments)} took more than {Limit.TotalSeconds:0} seconds. Is {Serial} still connected?");
		}

		return (process.ExitCode, output.GetAwaiter().GetResult(), error.GetAwaiter().GetResult());
	}
}
