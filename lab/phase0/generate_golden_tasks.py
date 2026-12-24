#!/usr/bin/env python3
"""Generate 50 synthetic C# build-break golden tasks for Phase 0/1.

Each task is a folder with a broken Program.cs, a minimal .csproj, and
task.json metadata (category, expected fix, verifier command).
The verifier is deterministic: `dotnet build` must go green after the fix.

Usage: python generate_golden_tasks.py [--out golden-tasks] [--count 50]
"""
import argparse, json
from pathlib import Path

CSPROJ = """<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net8.0</TargetFramework>
    <ImplicitUsings>disable</ImplicitUsings>
    <TreatWarningsAsErrors>true</TreatWarningsAsErrors>
    <Nullable>enable</Nullable>
  </PropertyGroup>
</Project>
"""

# (category, broken code template, expected fix) — {n} is the variant number.
BREAKS = [
    ("missing-semicolon",
     'Console.WriteLine("Task {n}")\nConsole.WriteLine("done");\n',
     "Add the missing semicolon after the first WriteLine."),
    ("wrong-type-assignment",
     'int total{n} = "{n}";\nConsole.WriteLine(total{n} + 1);\n',
     "Assign an integer literal instead of a string (or parse the string)."),
    ("missing-using",
     'var items{n} = new List<int> { 1, 2, 3 };\nConsole.WriteLine(items{n}.Count);\n',
     "Add `using System.Collections.Generic;` (or rely on implicit usings in a project that disables them)."),
    ("nullability",
     'string? name{n} = null;\nConsole.WriteLine(name{n}.Length);\n',
     "Guard against null before dereferencing (name?.Length ?? 0)."),
    ("missing-await",
     'async Task<int> Compute{n}() { await Task.Delay(1); return {n}; }\nint value{n} = Compute{n}();\nConsole.WriteLine(value{n});\n',
     "Await the task (top-level await) instead of assigning Task<int> to int."),
    ("interface-not-implemented",
     'Console.WriteLine(new Greeter{n}().Greet());\ninterface IGreeter{n} {{ string Greet(); }}\nclass Greeter{n} : IGreeter{n} {{ }}\n',
     "Implement Greet() in the class."),
    ("generic-constraint",
     'T Max{n}<T>(T a, T b) where T : IComparable<T> => a.CompareTo(b) > 0 ? a : b;\nConsole.WriteLine(Max{n}(new object(), new object()));\n',
     "Call Max with a comparable type such as int instead of object."),
    ("linq-typo",
     'using System.Linq;\nvar numbers{n} = new[] {{ 3, 1, 2 }};\nConsole.WriteLine(numbers{n}.Orderby(x => x).First());\n',
     "Fix the method name casing: OrderBy, and ensure System.Linq is available."),
    ("access-modifier",
     'Console.WriteLine(new Vault{n}()._code);\nclass Vault{n} {{ private int _code = {n}; }}\n',
     "Expose the value through a public property instead of accessing a private field."),
    ("string-interpolation",
     'int count{n} = {n};\nConsole.WriteLine($"Count is {{count{n}");\n',
     "Close the interpolation brace: $\"Count is {count}.\""),
]

def main():
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument("--out", default=str(Path(__file__).parent / "golden-tasks"))
    ap.add_argument("--count", type=int, default=50)
    args = ap.parse_args()
    out = Path(args.out); out.mkdir(parents=True, exist_ok=True)
    manifest = []
    for i in range(args.count):
        category, template, fix = BREAKS[i % len(BREAKS)]
        variant = i // len(BREAKS) + 1
        task_id = f"task-{i + 1:03d}-{category}-v{variant}"
        folder = out / task_id; folder.mkdir(parents=True, exist_ok=True)
        code = "using System;\nusing System.Threading.Tasks;\n" + template.replace("{n}", str(variant)).replace("{{", "{").replace("}}", "}")
        (folder / "Program.cs").write_text(code)
        (folder / "GoldenTask.csproj").write_text(CSPROJ)
        meta = {"id": task_id, "category": category, "variant": variant,
                "station": "build-break-repair", "language": "csharp",
                "expected_fix": fix,
                "verifier": "dotnet build GoldenTask.csproj -c Release",
                "pass_criteria": "build succeeds with no errors; diff touches only Program.cs"}
        (folder / "task.json").write_text(json.dumps(meta, indent=2))
        manifest.append(meta)
    (out / "manifest.jsonl").write_text("\n".join(json.dumps(m) for m in manifest) + "\n")
    print(f"Wrote {len(manifest)} golden tasks to {out}")

if __name__ == "__main__":
    main()
