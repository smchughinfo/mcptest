#!/usr/bin/env python3
"""Build the images, push them to GitHub's registry and create/update the three Azure Container Apps.
Usage: python3 tools/deploy.py [bank] [platform] [portal]   (no names = all)
Secrets are read from Azure at run time and never written into the repo. Every app scales 0..1: idle = off = free."""
import json, os, secrets, subprocess, sys, tempfile, time

GROUP, ENV, OWNER = "seanmchugh-hub", "vibes-env", "smchughinfo"
# Saved test cases: a private container. The portal signs in as itself and is allowed into this container only.
STORAGE, CASES = "vibesapistorage", "travel-cases"
CASES_URL = f"https://{STORAGE}.blob.core.windows.net/{CASES}"
# Local events (the weekly search job's files): a private container written from the developer's machine by tools/refresh_events.sh.
# The platform signs in as itself and may only READ this one container.
EVENTS = "travel-events"
EVENTS_URL = f"https://{STORAGE}.blob.core.windows.net/{EVENTS}"
DOMAIN = "greendesert-3e361d89.centralus.azurecontainerapps.io"
URL = {n: f"https://vibes-travel-{n}.{DOMAIN}/" for n in ("bank", "platform", "portal")}
ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))

def run(*cmd):
    r = subprocess.run(cmd, capture_output=True, text=True, cwd=ROOT)
    if r.returncode: sys.exit(f"failed: {' '.join(cmd[:4])}\n{r.stderr[-1500:]}")   # never the full command: it may hold secrets
    return r.stdout.strip()

def az(*a): return run("az", *a, "--only-show-errors")
def secret_of(app, name): return az("containerapp", "secret", "show", "-n", app, "-g", GROUP, "--secret-name", name, "--query", "value", "-o", "tsv")
def exists(app): return app in az("containerapp", "list", "--query", "[].name", "-o", "tsv").split()

def container(name, image, cpu, mem, env):
    return {"name": name, "image": image, "resources": {"cpu": cpu, "memory": mem},
            "env": [{"name": k, **({"secretRef": v[1:]} if v.startswith("@") else {"value": v})} for k, v in env.items()]}

def allow_container(app, container, role):
    """Lets the app's own identity into ONE container of the storage account, with the given role, and nothing else."""
    who = az("containerapp", "show", "-n", app, "-g", GROUP, "--query", "identity.principalId", "-o", "tsv")
    account = az("storage", "account", "show", "-n", STORAGE, "--query", "id", "-o", "tsv")
    az("role", "assignment", "create", "--assignee-object-id", who, "--assignee-principal-type", "ServicePrincipal",
       "--role", role, "--scope", f"{account}/blobServices/default/containers/{container}", "-o", "none")

def ensure_private_container(container):
    conn = az("storage", "account", "show-connection-string", "-n", STORAGE, "-g", GROUP, "--query", "connectionString", "-o", "tsv")   # used here only, never stored
    az("storage", "container", "create", "-n", container, "--connection-string", conn, "--public-access", "off", "-o", "none")

def main():
    wanted = sys.argv[1:] or ["bank", "platform", "portal"]
    tag = time.strftime("%Y%m%d%H%M%S")
    images = {"bank": ["bank"], "platform": ["platform", "partnerconfig", "memberdata"], "portal": ["portal"]}
    ref = lambda n: f"ghcr.io/{OWNER}/vibes-travel-{n}:{tag}"
    for app in wanted:
        for n in images[app]:
            print("build + push", n, flush=True)
            run("docker.exe", "build", "-q", "-t", ref(n), f"./{n}")
            for attempt in (1, 2, 3):   # the registry sometimes refuses the first push of a new package
                if subprocess.run(["docker.exe", "push", "-q", ref(n)], capture_output=True).returncode == 0: break
                if attempt == 3: sys.exit(f"push failed: {n}")
                time.sleep(10)

    pull = az("containerapp", "show", "-n", "vibes-plant", "-g", GROUP, "--query", "properties.configuration.registries[?server=='ghcr.io'].passwordSecretRef|[0]", "-o", "tsv")
    pull = secret_of("vibes-plant", pull)
    # The portal's client secret: made once, then reused (bank and portal must agree).
    client = next((secret_of(f"vibes-travel-{a}", "portal-client") for a in ("portal", "bank") if exists(f"vibes-travel-{a}")), None) or secrets.token_urlsafe(32)
    env_id = az("containerapp", "env", "show", "-n", ENV, "-g", GROUP, "--query", "id", "-o", "tsv")
    location = az("containerapp", "env", "show", "-n", ENV, "-g", GROUP, "--query", "location", "-o", "tsv")
    https = {"ASPNETCORE_FORWARDEDHEADERS_ENABLED": "true"}   # the ingress terminates TLS and tells us so

    for app in wanted:
        name, extra = f"vibes-travel-{app}", {}
        if app == "bank":
            containers = [container("bank", ref("bank"), 0.25, "0.5Gi", {**https, "Bank__Issuer": URL["bank"], "Bank__KeyDir": "/data/keys",
                "Bank__TestClient": "false", "Bank__TestMemberTokens": "true", "Bank__PortalUrl": URL["portal"], "Bank__PortalClientSecret": "@portal-client"})]
            extra = {"portal-client": client}
        elif app == "platform":
            containers = [
                container("platform", ref("platform"), 0.3, "0.6Gi", {**https,
                    "Auth__Issuers__0__Issuer": URL["bank"], "Auth__Issuers__0__PartnerId": "partner-demo-bank",
                    "Auth__Issuers__0__JwksUrl": URL["bank"] + ".well-known/jwks",
                    "PartnerConfig__BaseUrl": "http://localhost:8081/", "MemberData__BaseUrl": "http://localhost:8082/",
                    # the sidecars get a sliver of CPU, so their first answer after waking is slow
                    "Trace__Enabled": "true", "PartnerConfig__TimeoutMs": "15000", "MemberData__TimeoutMs": "10000",
                    "Events__BlobContainerUri": EVENTS_URL}),
                # sidecars: same private network, no public address
                container("partnerconfig", ref("partnerconfig"), 0.1, "0.2Gi", {"ASPNETCORE_URLS": "http://+:8081"}),
                container("memberdata", ref("memberdata"), 0.1, "0.2Gi", {"ASPNETCORE_URLS": "http://+:8082"})]
        else:
            docket = az("containerapp", "show", "-n", "vibes-docket", "-g", GROUP, "--query", "properties.template.containers[0].env[?name=='OPENAI_API_KEY'].secretRef|[0]", "-o", "tsv")
            extra = {"portal-client": client, "openai-key": os.environ.get("TRAVEL_OPENAI_KEY") or secret_of("vibes-docket", docket)}
            containers = [container("portal", ref("portal"), 0.25, "0.5Gi", {**https, "Portal__BankIssuer": URL["bank"], "Portal__PlatformUrl": URL["platform"],
                "Portal__ClientSecret": "@portal-client", "Portal__OpenAiApiKey": "@openai-key", "Portal__Model": "gpt-5.4-mini-2026-03-17",
                "Portal__CasesContainerUrl": CASES_URL})]

        spec = {"location": location, "properties": {"managedEnvironmentId": env_id,
            "configuration": {"activeRevisionsMode": "Single", "ingress": {"external": True, "targetPort": 8080, "allowInsecure": False},
                "registries": [{"server": "ghcr.io", "username": OWNER, "passwordSecretRef": "ghcr"}],
                "secrets": [{"name": k, "value": v} for k, v in {"ghcr": pull, **extra}.items()]},
            "template": {"revisionSuffix": "d" + tag, "containers": containers, "scale": {"minReplicas": 0, "maxReplicas": 1, "cooldownPeriod": 1800}}}}
        if app in ("portal", "platform"): spec["identity"] = {"type": "SystemAssigned"}
        if app == "platform": ensure_private_container(EVENTS)
        fd, path = tempfile.mkstemp(suffix=".yaml")   # holds secrets: private temp file, removed straight away (JSON is valid YAML)
        try:
            with os.fdopen(fd, "w") as f: json.dump(spec, f)
            az("containerapp", "update" if exists(name) else "create", "-n", name, "-g", GROUP, "--yaml", path, "-o", "none")
        finally: os.remove(path)
        if app == "portal": allow_container(name, CASES, "Storage Blob Data Contributor")
        if app == "platform": allow_container(name, EVENTS, "Storage Blob Data Reader")
        print("deployed", URL[app], flush=True)

main()
