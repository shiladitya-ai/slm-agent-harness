#!/usr/bin/env python3
"""Validate SpindleHarness Phase 4a0 config registries. Zero dependencies.

Beyond parsing, this enforces the invariants the setup wizard promises:
- registries: typed, non-empty fields; unique ids; known categories,
  statuses and roles; auth by env-var NAME only (never a secret value).
- models: roles must be a subset of the provider's rolesAllowed; the
  teacher role additionally requires an explicit permissive `license`
  on the model (Apache-2.0 / MIT) and a provider that allows teacher —
  closed direct providers can never be teacher for the published SLM.
- the project-profile schema's examples are validated against the
  schema itself (subset validator: type/required/enum/const/pattern/
  minimum/minItems/$ref/properties/items), plus semantic checks:
  provider/model references exist with the right category, the
  default model is not `planned`, secret-class routing stays
  local-only, baseUrl is https without embedded credentials.
- a real profile is validated the same way when present at
  .spindle/config.json (or --profile PATH). Absence is fine: a fresh
  clone has no profile yet. `--require-profile` makes absence a failure
  (the Step 8 go-live check).

Usage: python lab/validate_config.py [--profile PATH] [--require-profile]
Exit code 0 = all checks pass, 1 = failures printed.
"""
import argparse
import json
import re
import sys
from pathlib import Path
from urllib.parse import urlparse

ROOT = Path(__file__).resolve().parents[1]
ENV_NAME = re.compile(r"^[A-Z][A-Z0-9_]*$")
CATEGORIES = {"repository", "cicd", "work-items", "model-providers", "sandbox", "mcp"}
STATUSES = {"available", "planned"}
CLOSED_DIRECT = {"openai-direct", "anthropic-direct", "google-direct"}
MODEL_ROLES = {"teacher", "inference", "judge", "shadow", "embedding"}
TEACHER_LICENSES = {"Apache-2.0", "MIT"}
CAPABILITY_KEYS = {
    "supportsArtifacts", "supportsBranchProtectionRead", "supportsCancelRun",
    "supportsDraftPr", "supportsRequiredChecks", "supportsReviewThreads",
    "supportsStatusChecks", "supportsTestResults", "supportsWebhooks",
    "webhookSigning",
}

failures = []


def check(ok, label, detail=""):
    print(("PASS " if ok else "FAIL ") + label + (f" — {detail}" if detail and not ok else ""))
    if not ok:
        failures.append(label)
    return ok


def is_int(v):
    return isinstance(v, int) and not isinstance(v, bool)


def load(rel):
    path = ROOT / rel
    try:
        return json.loads(path.read_text(encoding="utf-8"))
    except Exception as exc:  # noqa: BLE001 - report any parse failure plainly
        check(False, f"{rel} parses", str(exc))
        return None


def validate_against_schema(instance, schema, root_schema, path="$"):
    """Validate the JSON-Schema subset project-profile.schema.json uses."""
    errors = []
    if "$ref" in schema:
        ref = schema["$ref"]
        if not ref.startswith("#/$defs/"):
            return [f"{path}: unsupported $ref {ref}"]
        return validate_against_schema(
            instance, root_schema["$defs"][ref.split("/")[-1]], root_schema, path)
    if "const" in schema and instance != schema["const"]:
        errors.append(f"{path}: must equal {schema['const']!r}, got {instance!r}")
    if "enum" in schema and instance not in schema["enum"]:
        errors.append(f"{path}: {instance!r} not in {schema['enum']}")
    types = schema.get("type")
    if types:
        types = [types] if isinstance(types, str) else types
        type_ok = any(
            (t == "object" and isinstance(instance, dict))
            or (t == "array" and isinstance(instance, list))
            or (t == "string" and isinstance(instance, str))
            or (t == "boolean" and isinstance(instance, bool))
            or (t == "integer" and is_int(instance))
            or (t == "number" and isinstance(instance, (int, float))
                and not isinstance(instance, bool))
            or (t == "null" and instance is None)
            for t in types)
        if not type_ok:
            return errors + [f"{path}: expected type {types}, got {type(instance).__name__}"]
    if isinstance(instance, str) and "pattern" in schema:
        if not re.search(schema["pattern"], instance):
            errors.append(f"{path}: {instance!r} does not match {schema['pattern']}")
    if isinstance(instance, (int, float)) and not isinstance(instance, bool):
        if "minimum" in schema and instance < schema["minimum"]:
            errors.append(f"{path}: {instance} below minimum {schema['minimum']}")
    if isinstance(instance, dict):
        for req in schema.get("required", []):
            if req not in instance:
                errors.append(f"{path}: missing required {req!r}")
        for key, subschema in schema.get("properties", {}).items():
            if key in instance:
                errors += validate_against_schema(
                    instance[key], subschema, root_schema, f"{path}.{key}")
    if isinstance(instance, list):
        if "minItems" in schema and len(instance) < schema["minItems"]:
            errors.append(f"{path}: fewer than {schema['minItems']} items")
        if "items" in schema:
            for i, item in enumerate(instance):
                errors += validate_against_schema(
                    item, schema["items"], root_schema, f"{path}[{i}]")
    return errors


def check_profile_semantics(profile, label, by_id, models_by_id):
    cat_for_key = {"repository": "repository", "cicd": "cicd",
                   "workItems": "work-items", "sandbox": "sandbox"}
    project_ids = set()
    for proj in profile.get("projects", []) if isinstance(profile, dict) else []:
        pid = proj.get("id", "<missing>")
        check(pid not in project_ids, f"{label}: project id unique: {pid}")
        project_ids.add(pid)
        prov = proj.get("providers", {})
        for key, cat in cat_for_key.items():
            sel = prov.get(key) or {}
            sel_id = sel.get("provider")
            check(sel_id in by_id and by_id[sel_id].get("category") == cat,
                  f"{label}: {key} provider exists in {cat}", str(sel_id))
            env = sel.get("authEnv")
            check(env is None or (isinstance(env, str) and bool(ENV_NAME.match(env))),
                  f"{label}: {key} authEnv is a name only", repr(env))
            base = sel.get("baseUrl")
            if base is not None:
                parsed = urlparse(base) if isinstance(base, str) else None
                check(parsed is not None and parsed.scheme == "https"
                      and not parsed.username and not parsed.password,
                      f"{label}: {key} baseUrl is https without credentials", repr(base))
        models_sel = prov.get("models") or {}
        for sel_id in models_sel.get("providers", []):
            check(sel_id in by_id and by_id[sel_id].get("category") == "model-providers",
                  f"{label}: model provider exists: {sel_id}")
        for sid in (prov.get("mcp") or {}).get("servers", []):
            check(sid in by_id and by_id[sid].get("category") == "mcp",
                  f"{label}: mcp server exists: {sid}")
        default_model = models_sel.get("defaultModel")
        if default_model is not None:
            check(default_model in models_by_id,
                  f"{label}: defaultModel exists in model registry", str(default_model))
            if default_model in models_by_id:
                check(models_by_id[default_model].get("status") == "available",
                      f"{label}: defaultModel is available, not planned",
                      f"{default_model} is {models_by_id[default_model].get('status')}")
        teacher = models_sel.get("teacherModel")
        if teacher is not None:
            check(teacher in models_by_id,
                  f"{label}: teacherModel exists in model registry", str(teacher))
            if teacher in models_by_id:
                check("teacher" in models_by_id[teacher].get("rolesAllowed", []),
                      f"{label}: teacherModel holds the teacher role", teacher)
        routing = proj.get("routing") or {}
        check(routing.get("secretDataClassMode", "local-only") == "local-only",
              f"{label}: secret-class data routes local-only",
              str(routing.get("secretDataClassMode")))
        station_ids = set()
        for st in proj.get("stations", []):
            sid = st.get("id", "<missing>")
            check(sid not in station_ids, f"{label}: station id unique: {sid}")
            station_ids.add(sid)
            if st.get("model") is not None:
                check(st["model"] in models_by_id,
                      f"{label}: station model exists: {st['model']}")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--profile", help="profile JSON to validate "
                        "(default: .spindle/config.json if present)")
    parser.add_argument("--require-profile", action="store_true",
                        help="fail when no profile exists (Step 8 go-live)")
    args = parser.parse_args()

    providers_doc = load("config/provider-registry.json")
    models_doc = load("config/model-registry.json")
    schema_doc = load("config/project-profile.schema.json")
    if not all([providers_doc, models_doc, schema_doc]):
        print(f"\n{len(failures)} failure(s)")
        return 1

    for name, doc in [("provider-registry", providers_doc),
                      ("model-registry", models_doc)]:
        check(is_int(doc.get("schemaVersion")) and doc["schemaVersion"] >= 1,
              f"{name} has integer schemaVersion >= 1", repr(doc.get("schemaVersion")))

    providers = providers_doc.get("providers", [])
    check(isinstance(providers, list) and len(providers) > 0,
          "provider-registry providers is a non-empty list")
    by_id = {}
    for p in providers if isinstance(providers, list) else []:
        if not check(isinstance(p, dict), "provider entry is an object", repr(p)[:80]):
            continue
        pid = p.get("id", "<missing>")
        check(isinstance(pid, str) and bool(pid), f"provider id is a non-empty string: {pid!r}")
        check(pid not in by_id, f"provider id unique: {pid}")
        by_id[pid] = p
        check(p.get("category") in CATEGORIES, f"{pid} category known", str(p.get("category")))
        check(p.get("status") in STATUSES, f"{pid} status known", str(p.get("status")))
        check(isinstance(p.get("displayName"), str) and bool(p["displayName"].strip()),
              f"{pid} displayName non-empty")
        caps = p.get("capabilities")
        check(isinstance(caps, dict) and CAPABILITY_KEYS <= set(caps)
              and all(isinstance(caps[k], bool) for k in CAPABILITY_KEYS - {"webhookSigning"})
              and caps.get("webhookSigning") in ("hmac", "basic", "token", "none"),
              f"{pid} capabilities complete and typed")
        auth = p.get("auth")
        check(isinstance(auth, dict) and isinstance(auth.get("method"), str)
              and bool(auth["method"]),
              f"{pid} auth has a method")
        env = auth.get("envVar") if isinstance(auth, dict) else "<invalid>"
        check(env is None or (isinstance(env, str) and bool(ENV_NAME.match(env))),
              f"{pid} auth is env-var name only", repr(env))
        roles = p.get("rolesAllowed")
        check(isinstance(roles, list) and len(roles) > 0
              and all(isinstance(r, str) and r for r in roles),
              f"{pid} rolesAllowed non-empty", repr(roles))
        if p.get("category") == "model-providers":
            check(isinstance(roles, list) and set(roles) <= MODEL_ROLES,
                  f"{pid} roles are known model roles", repr(roles))
        check(isinstance(p.get("dataTerms"), str) and bool(p["dataTerms"].strip()),
              f"{pid} dataTerms non-empty")
        if pid in CLOSED_DIRECT:
            check("teacher" not in (roles or []),
                  f"{pid} never teacher for published SLM")
    for cat in CATEGORIES:
        check(any(p.get("category") == cat for p in by_id.values()),
              f"category covered: {cat}")
    for cat in CATEGORIES:
        check(any(p.get("category") == cat and p.get("status") == "available"
                  and (p.get("auth") or {}).get("envVar") is None
                  for p in by_id.values()),
              f"zero-cloud available default exists: {cat}")

    models = models_doc.get("models", [])
    check(isinstance(models, list) and len(models) > 0,
          "model-registry models is a non-empty list")
    models_by_id = {}
    for m in models if isinstance(models, list) else []:
        if not check(isinstance(m, dict), "model entry is an object", repr(m)[:80]):
            continue
        mid = m.get("id", "<missing>")
        check(mid not in models_by_id, f"model id unique: {mid}")
        models_by_id[mid] = m
        check(m.get("class") in ("local", "cloud"), f"{mid} class local/cloud")
        provider = by_id.get(m.get("provider"))
        check(provider is not None, f"{mid} provider exists", str(m.get("provider")))
        if provider is not None:
            check(provider.get("category") == "model-providers",
                  f"{mid} provider is a model provider")
        for field in ("displayName", "modelId", "versionPin"):
            check(isinstance(m.get(field), str) and bool(m[field].strip()),
                  f"{mid} {field} non-empty")
        check(m.get("status") in STATUSES, f"{mid} status known", str(m.get("status")))
        roles = m.get("rolesAllowed")
        check(isinstance(roles, list) and len(roles) > 0 and set(roles) <= MODEL_ROLES,
              f"{mid} rolesAllowed are known model roles", repr(roles))
        if provider is not None and isinstance(roles, list):
            check(set(roles) <= set(provider.get("rolesAllowed") or []),
                  f"{mid} roles within provider {m.get('provider')} rolesAllowed",
                  f"{roles} vs {provider.get('rolesAllowed')}")
        if isinstance(roles, list) and "teacher" in roles:
            check(m.get("provider") not in CLOSED_DIRECT,
                  f"{mid} teacher role only on license-clean provider")
            check(m.get("license") in TEACHER_LICENSES,
                  f"{mid} teacher license is explicit and permissive",
                  f"license={m.get('license')!r}; set it only after verifying "
                  "the model license permits distillation")

    check(isinstance(schema_doc.get("$schema"), str)
          and schema_doc["$schema"].startswith("https://json-schema.org/"),
          "project-profile schema declares JSON Schema dialect")
    examples = schema_doc.get("examples", [])
    check(isinstance(examples, list) and len(examples) >= 1,
          "project-profile schema has at least one example")
    for i, ex in enumerate(examples if isinstance(examples, list) else []):
        errors = validate_against_schema(ex, schema_doc, schema_doc)
        check(not errors, f"example[{i}] valid against its own schema",
              "; ".join(errors))
        check_profile_semantics(ex, f"example[{i}]", by_id, models_by_id)

    profile_path = Path(args.profile) if args.profile else ROOT / ".spindle" / "config.json"
    if profile_path.exists():
        try:
            profile = json.loads(profile_path.read_text(encoding="utf-8"))
        except Exception as exc:  # noqa: BLE001
            check(False, f"profile {profile_path} parses", str(exc))
            profile = None
        if profile is not None:
            errors = validate_against_schema(profile, schema_doc, schema_doc)
            check(not errors, f"profile {profile_path} valid against schema",
                  "; ".join(errors))
            check_profile_semantics(profile, "profile", by_id, models_by_id)
    elif args.require_profile:
        check(False, f"profile exists at {profile_path}",
              "setup Step 8 requires a written .spindle/config.json")
    else:
        print(f"NOTE no profile at {profile_path} yet (fresh clone); "
              "use --require-profile at go-live")

    print(f"\n{'ALL CHECKS PASSED' if not failures else str(len(failures)) + ' FAILURE(S)'}"
          f" ({len(by_id)} providers, {len(models_by_id)} models)")
    return 0 if not failures else 1


if __name__ == "__main__":
    sys.exit(main())
