"""Helpers shared by the live test scripts (tools/test_*.py) and tools/dbsnapshot.py. Nothing here knows about any one test.

The Docker and curl commands are settings, not assumptions: set DOCKER and CURL in the environment if yours are called something else
(for example DOCKER=docker.exe CURL=curl.exe on Windows with Docker Desktop, when the Linux ones cannot reach the containers).
"""
import json, os, shlex, sqlite3, subprocess, sys, tempfile, time

DOCKER = shlex.split(os.environ.get("DOCKER", "docker"))
CURL = shlex.split(os.environ.get("CURL", "curl"))

_fails = 0

def check(name, ok, detail=""):
    """Prints PASS or FAIL for one check and counts failures; finish() turns the count into the exit code."""
    global _fails
    print(("PASS " if ok else "FAIL ") + name + ("" if ok else f"  ({str(detail)[:240]})"))
    _fails += 0 if ok else 1

def finish():
    sys.exit(1 if _fails else 0)

def failures():
    return _fails

def docker(*args, **kw):
    return subprocess.run([*DOCKER, *args], capture_output=True, **kw)

def curl(*args, input=None):
    """Runs curl and returns its output as text. Raises nothing: a failed call is an empty string."""
    return subprocess.run([*CURL, "-s", *args], input=input, capture_output=True).stdout.decode(errors="replace")

def healthy(url):
    return curl("-m", "3", url + "/health") == '{"status":"ok"}'

def up(url, tries=40):
    """Waits until a service answers /health."""
    for _ in range(tries):
        if healthy(url): return True
        time.sleep(1)
    return False

def mint(container, **kv):
    """A signed test token from the platform's own test helper (local copy only: it needs Auth:TestKeyDir)."""
    return docker("exec", container, "dotnet", "Platform.dll", "mint-token", *[f"{k}={v}" for k, v in kv.items()]).stdout.decode().strip()

def logs(*containers):
    """Everything the containers have written to their logs (both streams)."""
    out = ""
    for c in containers:
        r = docker("logs", c)
        out += r.stdout.decode(errors="replace") + r.stderr.decode(errors="replace")
    return out

def database(container, path):
    """A read-only look at a container's SQLite database: copies it (and its write-ahead files, which hold the newest rows) to a temp folder."""
    folder = tempfile.mkdtemp(prefix="mcptest-")
    for suffix in ("", "-wal", "-shm"):
        docker("cp", f"{container}:{path}{suffix}", os.path.join(folder, "copy.db" + suffix))
    return sqlite3.connect(os.path.join(folder, "copy.db"))

def mcp(base, token, method, params=None, timeout=15):
    """One JSON-RPC call to a platform's /mcp. Returns (http status, parsed reply or None)."""
    body = {"jsonrpc": "2.0", "id": 1, "method": method}
    if params is not None: body["params"] = params
    headers = ["-H", "Content-Type: application/json", "-H", "Accept: application/json, text/event-stream"]
    if token is not None: headers += ["-H", f"Authorization: Bearer {token}"]
    out = curl("-m", str(timeout), "-w", "\n%{http_code}", "-X", "POST", base + "/mcp", *headers, "--data-binary", "@-", input=json.dumps(body).encode())
    text, _, code = out.rpartition("\n")
    data = next((json.loads(l[5:]) for l in text.splitlines() if l.startswith("data:")), None)
    return int(code), data

def tool(base, token, name, arguments=None):
    """Calls a tool. Returns (http status, parsed JSON answer or None, true if the tool said isError)."""
    code, data = mcp(base, token, "tools/call", {"name": name, "arguments": arguments or {}})
    result = (data or {}).get("result", {})
    try: return code, json.loads(result["content"][0]["text"]), bool(result.get("isError"))
    except Exception: return code, None, bool(result.get("isError"))

def request(base, method, path):
    """One plain HTTP call. Returns (http status, parsed JSON body or None)."""
    out = curl("-m", "10", "-X", method, "-w", "\n%{http_code}", base + path)
    body, _, code = out.rpartition("\n")
    try: data = json.loads(body)
    except Exception: data = None
    return int(code), data
