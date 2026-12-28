#!/usr/bin/env python3
"""Validate SpindleHarness Phase 4a0 config registries. Zero dependencies (stdlib only).

Checks:
- config/provider-registry.json and config/model-registry.json parse and
  carry schemaVersion, unique ids, known categories/statuses, required
  fields, and auth by env-var NAME only (never a secret value).
- Model registry provider references exist in the provider registry.
- Teacher role is never allowed on closed direct providers.
- config/project-profile.schema.json parses, and every provider/model
  reference in its examples exists in the registries (category-checked).

Usage: python lab/validate_config.py   (from repo root, any cwd works)
Exit code 0 = all checks pass, 1 = failures printed.
"""
import json
import re
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
ENV_NAME = re.compile(r"^[A-Z][A-Z0-9_]*$")
CATEGORIES = {"repository", "cicd", "work-items", "model-providers", "sandbox", "mcp"}
STATUSES = {"available", "planned"}
CLOSED_DIRECT = {"openai-direct", "anthropic-direct", "google-direct"}

failures = []


def check(ok, label, detail=""):
    print(("PASS " if ok else "FAIL ") + label + (f" — {detail}" if detail and not ok else ""))
    if not ok:
        failures.append(label)


def load(rel):
    path = ROOT / rel
    try:
        return json.loads(path.read_text(encoding="utf-8"))
    except Exception as exc:  # noqa: BLE001 - report any parse failure plainly
        check(False, f"{rel} parses", str(exc))
        return None


def main():
    providers_doc = load("config/provider-registry.json")
    models_doc = load("config/model-registry.json")
    schema_doc = load("config/project-profile.schema.json")
    if not all([providers_doc, models_doc, schema_doc]):
        print(f"\n{len(failures)} failure(s)")
        return 1

    for name, doc in [("provider-registry", providers_doc), ("model-registry", models_doc)]:
        check(isinstance(doc.get("schemaVersion"), int), f"{name} has integer schemaVersion")

    providers = providers_doc.get("providers", [])
    by_id = {}
    for p in providers:
        pid = p.get("id", "<missing>")
        check(pid not in by_id, f"provider id unique: {pid}")
        by_id[pid] = p
        check(p.get("category") in CATEGORIES, f"{pid} category known", str(p.get("category")))
        check(p.get("status") in STATUSES, f"{pid} status known", str(p.get("status")))
        for field in ("displayName", "capabilities", "auth", "rolesAllowed", "dataTerms"):
            check(field in p, f"{pid} has {field}")
        env = (p.get("auth") or {}).get("envVar")
        check(env is None or bool(ENV_NAME.match(env)), f"{pid} auth is env-var name only", str(env))
        if pid in CLOSED_DIRECT:
            check("teacher" not in p.get("rolesAllowed", []),
                  f"{pid} never teacher for published SLM")
    for cat in CATEGORIES:
        check(any(p.get("category") == cat for p in providers), f"category covered: {cat}")
    check(any(p.get("status") == "available" for p in providers),
          "at least one zero-cloud available provider")

    models = models_doc.get("models", [])
    model_ids = set()
    for m in models:
        mid = m.get("id", "<missing>")
        check(mid not in model_ids, f"model id unique: {mid}")
        model_ids.add(mid)
        check(m.get("class") in ("local", "cloud"), f"{mid} class local/cloud")
        check(m.get("provider") in by_id, f"{mid} provider exists", str(m.get("provider")))
        if m.get("provider") in by_id:
            check(by_id[m["provider"]].get("category") == "model-providers",
                  f"{mid} provider is a model provider")
        for field in ("displayName", "modelId", "rolesAllowed", "versionPin", "status"):
            check(field in m, f"{mid} has {field}")
        if "teacher" in m.get("rolesAllowed", []):
            check(m.get("provider") not in CLOSED_DIRECT,
                  f"{mid} teacher role only on license-clean provider")

    check(schema_doc.get("$schema", "").startswith("https://json-schema.org/"),
          "project-profile schema declares JSON Schema dialect")
    examples = schema_doc.get("examples", [])
    check(len(examples) >= 1, "project-profile schema has at least one example")
    cat_for_key = {"repository": "repository", "cicd": "cicd",
                   "workItems": "work-items", "sandbox": "sandbox"}
    for ex in examples:
        check(isinstance(ex.get("schemaVersion"), int), "example has schemaVersion")
        for proj in ex.get("projects", []):
            prov = proj.get("providers", {})
            for key, cat in cat_for_key.items():
                pid = (prov.get(key) or {}).get("provider")
                check(pid in by_id and by_id[pid].get("category") == cat,
                      f"example {key} provider exists in {cat}", str(pid))
                env = (prov.get(key) or {}).get("authEnv")
                check(env is None or bool(ENV_NAME.match(env)),
                      f"example {key} authEnv is a name only", str(env))
            for pid in (prov.get("models") or {}).get("providers", []):
                check(pid in by_id and by_id[pid].get("category") == "model-providers",
                      f"example model provider exists: {pid}")
            for sid in (prov.get("mcp") or {}).get("servers", []):
                check(sid in by_id and by_id[sid].get("category") == "mcp",
                      f"example mcp server exists: {sid}")
            for field in ("defaultModel", "teacherModel"):
                mid = (prov.get("models") or {}).get(field)
                if mid is not None:
                    check(mid in model_ids, f"example {field} exists in model registry", str(mid))
            for st in proj.get("stations", []):
                if st.get("model") is not None:
                    check(st["model"] in model_ids,
                          f"example station model exists: {st['model']}")

    print(f"\n{'ALL CHECKS PASSED' if not failures else str(len(failures)) + ' FAILURE(S)'}"
          f" ({len(providers)} providers, {len(models)} models)")
    return 0 if not failures else 1


if __name__ == "__main__":
    sys.exit(main())
