# Phase 0 environment check (Windows PowerShell)
# Verifies the prerequisites for the SpindleHarness baseline on RTX 5060 8GB / 32GB RAM.

$checks = @(
    @{ Name = "NVIDIA GPU + driver"; Cmd = { nvidia-smi --query-gpu=name,memory.total,driver_version --format=csv,noheader } },
    @{ Name = ".NET SDK";            Cmd = { dotnet --version } },
    @{ Name = "Python";              Cmd = { python --version } },
    @{ Name = "Git";                 Cmd = { git --version } },
    @{ Name = "Ollama";              Cmd = { ollama --version } },
    @{ Name = "Ollama models";       Cmd = { ollama list } }
)

foreach ($check in $checks) {
    Write-Host "`n== $($check.Name) ==" -ForegroundColor Cyan
    try { & $check.Cmd } catch { Write-Host "NOT FOUND: $($check.Name)" -ForegroundColor Yellow }
}

Write-Host "`nNext: ollama pull qwen3:4b   then   python lab\phase0\benchmark.py --provider ollama --model qwen3:4b --context 8192"
