using System.Security.Cryptography;
using System.Text;

namespace SpindleHarness.Core;

/// Policy lives outside the agent's writable workspace and is versioned.
/// Approval is a capability over a hash, not a boolean: any edit to the
/// proposed action invalidates it.
public sealed record Policy(string Version, IReadOnlyList<string> AllowedPaths, IReadOnlyList<string> ForbiddenPaths)
{
    public bool IsPathAllowed(string relativePath) =>
        AllowedPaths.Any(p => relativePath.StartsWith(p, StringComparison.OrdinalIgnoreCase)) &&
        !ForbiddenPaths.Any(p => relativePath.StartsWith(p, StringComparison.OrdinalIgnoreCase));

    public static Policy GoldenTaskDefault() => new("policy-v1",
        AllowedPaths: ["Program.cs"],
        ForbiddenPaths: ["GoldenTask.csproj", "task.json", "config/", ".git/"]);
}

public sealed record Approval(string ActionHash, string PolicyVersion, string Approver, DateTimeOffset ExpiresAt)
{
    public bool IsValidFor(string actionHash, string policyVersion) =>
        ActionHash == actionHash && PolicyVersion == policyVersion && DateTimeOffset.UtcNow < ExpiresAt;

    public static string HashAction(string tool, string canonicalArgs, string diff)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes($"{tool}\n{canonicalArgs}\n{diff}"));
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }
}
