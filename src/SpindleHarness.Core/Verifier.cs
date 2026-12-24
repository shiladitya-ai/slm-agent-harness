using System.Diagnostics;

namespace SpindleHarness.Core;

public sealed record BuildResult(bool Success, string Output);

/// Deterministic verifier: the compiler decides, never the model.
public static class Verifier
{
    public static async Task<BuildResult> DotnetBuildAsync(string projectPath, CancellationToken ct)
    {
        var psi = new ProcessStartInfo("dotnet", $"build \"{projectPath}\" -c Release --nologo -v q")
        {
            RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false,
        };
        using var proc = Process.Start(psi)!;
        // Read both streams concurrently: sequential reads can deadlock when
        // the child fills the stderr pipe while we wait on stdout.
        var stdoutTask = proc.StandardOutput.ReadToEndAsync(ct);
        var stderrTask = proc.StandardError.ReadToEndAsync(ct);
        await proc.WaitForExitAsync(ct);
        var stdout = await stdoutTask;
        var stderr = await stderrTask;
        return new BuildResult(proc.ExitCode == 0, stdout + stderr);
    }
}
