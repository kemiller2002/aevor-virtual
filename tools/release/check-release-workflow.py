#!/usr/bin/env python3
"""Static guard for .github/workflows/release-database.yml (WI-0212).

GitHub skips a job whose `needs` failed, so "a failed staging deployment stops
production" is true exactly when the job graph says so. This checks the graph and
the approval rules, and `--self-check` proves the guard rejects each way of
breaking them. Usage: check-release-workflow.py [workflow.yml] | --self-check
"""
import copy, re, sys
import yaml

DEFAULT = ".github/workflows/release-database.yml"


def problems(doc, text):
    p = []
    on = doc.get(True, doc.get("on"))  # PyYAML reads the key `on` as True
    if set(on) != {"workflow_dispatch"}:
        p.append("the release must be triggered by workflow_dispatch only")
    jobs = doc["jobs"]
    for name in ("sign", "deploy-staging", "deploy-production"):
        if name not in jobs:
            p.append(f"job {name} is missing")
    if p:
        return p
    envs = {n: jobs[n].get("environment") for n in jobs}
    if envs["deploy-staging"] != "staging":
        p.append("deploy-staging must use environment staging")
    if envs["deploy-production"] != "production":
        p.append("deploy-production must use environment production")
    needs = jobs["deploy-production"].get("needs")
    needs = [needs] if isinstance(needs, str) else (needs or [])
    if "deploy-staging" not in needs:
        p.append("deploy-production must need deploy-staging")
    stg = jobs["deploy-staging"].get("needs")
    stg = [stg] if isinstance(stg, str) else (stg or [])
    if "sign" not in stg:
        p.append("deploy-staging must need sign")
    for name in ("sign", "deploy-staging", "deploy-production"):
        j = jobs[name]
        if "if" in j:
            p.append(f"job {name} has an `if:`; it could run after a failed dependency")
        if j.get("continue-on-error"):
            p.append(f"job {name} has continue-on-error")
        for s in j.get("steps", []):
            if s.get("continue-on-error") and "upload-artifact" not in str(s.get("uses", "")):
                p.append(f"job {name} step {s.get('name')!r} has continue-on-error")
    code = "\n".join(l for l in text.splitlines() if not l.lstrip().startswith("#"))
    if "--allow-drops" in code:
        p.append("--allow-drops must never appear in the release path")
    if re.search(r"--approve(?!-plan)\b", code):
        p.append("the workflow must not pass --approve; approval goes through --approve-plan <id>")
    for name in ("deploy-staging", "deploy-production"):
        if not any(s.get("if") == "always()" and "upload-artifact" in str(s.get("uses", "")) for s in jobs[name]["steps"]):
            p.append(f"job {name} must upload its diagnostics with if: always()")
    return p


def load(path):
    text = open(path).read()
    return yaml.safe_load(text), text


def self_check(path):
    doc, text = load(path)
    base = problems(doc, text)
    if base:
        print("baseline is not clean:", *base, sep="\n  ")
        return 1
    mutants = {}
    m = copy.deepcopy(doc); m["jobs"]["deploy-production"]["needs"] = ["sign"]; mutants["production does not need staging"] = (m, text)
    m = copy.deepcopy(doc); m["jobs"]["deploy-production"]["if"] = "always()"; mutants["production runs after failure"] = (m, text)
    m = copy.deepcopy(doc); m["jobs"]["deploy-staging"]["continue-on-error"] = True; mutants["staging failure ignored"] = (m, text)
    m = copy.deepcopy(doc); m["jobs"]["deploy-production"]["environment"] = "staging"; mutants["production not gated by its environment"] = (m, text)
    mutants["--approve in default path"] = (doc, text + "\n          strata deploy --confirm --approve\n")
    mutants["--allow-drops in default path"] = (doc, text + "\n          strata deploy --allow-drops\n")
    bad = 0
    for label, (d, t) in mutants.items():
        if problems(d, t):
            print(f"ok   guard rejects: {label}")
        else:
            print(f"FAIL guard accepts: {label}"); bad += 1
    return 1 if bad else 0


if __name__ == "__main__":
    args = sys.argv[1:]
    if args and args[0] == "--self-check":
        sys.exit(self_check(args[1] if len(args) > 1 else DEFAULT))
    doc, text = load(args[0] if args else DEFAULT)
    found = problems(doc, text)
    for f in found:
        print("FAIL", f)
    print("release workflow graph and approval rules hold" if not found else "")
    sys.exit(1 if found else 0)
