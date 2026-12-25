#!/usr/bin/env python3
"""Verify the QLoRA training environment before installing anything heavy."""
import importlib.util, subprocess, sys
print("python", sys.version.split()[0])
for mod in ["torch", "unsloth", "trl", "datasets", "peft", "bitsandbytes"]:
    print(mod, "OK" if importlib.util.find_spec(mod) else "missing")
try:
    import torch
    print("cuda available", torch.cuda.is_available())
    if torch.cuda.is_available():
        print("gpu", torch.cuda.get_device_name(0),
              round(torch.cuda.get_device_properties(0).total_memory / 2**30, 1), "GiB")
except ImportError:
    print("torch not installed yet")
print(subprocess.run(["nvidia-smi", "--query-gpu=name,memory.total,driver_version",
                      "--format=csv,noheader"], capture_output=True, text=True).stdout.strip())
