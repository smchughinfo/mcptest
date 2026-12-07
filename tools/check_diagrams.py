#!/usr/bin/env python3
"""Fails when a diagram names something that no longer exists, so the Diagrams tab cannot drift from the code.
Reads every piece of text in tools/diagrams.py and tools/system_design_fig.py and looks for three kinds of names:
  * file names (RecommendationTools.cs, publish.sh): the file must exist somewhere in the repo;
  * error codes (UNKNOWN_LOCATION): the code must appear in the source;
  * code names (RecommendationPipeline, PartnerTermMaps, IsBanned): the word must appear in the source or the database tables.
Outside product names are listed in OUTSIDE below. Run by publish.sh; exit 1 lists every name that was not found."""
import ast, os, re, sys

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), ".."))
SKIP_DIRS = {"bin", "obj", ".git", "node_modules", "__pycache__"}
TEXT_EXT = {".cs", ".csproj", ".py", ".js", ".sh", ".yml", ".json", ".html", ".css", ".md", ".txt"}
OUTSIDE = {"OpenAI", "OpenIddict", "GitHub", "JavaScript", "SQLite", "WAL", "PKCE", "JWT", "JwtBearer", "RS256", "HttpOnly", "JSON", "HTTPS", "HTTP", "OAuth", "OpenID", "ASP", "NET", "MCP", "Docker", "Azure",
           "DejaVu", "Blob", "Static", "Web", "App", "Container", "Apps", "Bearer", "Identity", "Tools", "Intake", "Decisions", "Services", "Browser", "Platform", "Portal", "Bank", "Offers", "Terms", "Locations", "PrimaryKey"}

def repo_files():
    for d, dirs, names in os.walk(ROOT):
        dirs[:] = [x for x in dirs if x not in SKIP_DIRS]
        for n in names:
            yield os.path.join(d, n)

files = list(repo_files())
basenames = {os.path.basename(f) for f in files}
corpus = ""
for f in files:
    if os.path.basename(f) in ("diagrams.py", "check_diagrams.py", "system_design_fig.py", "code_flow_fig.py", "login_flow_fig.py") or os.path.splitext(f)[1] not in TEXT_EXT or os.path.getsize(f) > 400_000: continue
    if os.sep + "docs" + os.sep in f or f.endswith("POLISH_PLAN.md") or f.endswith("AI_LOG.md"): continue   # history is not the code
    try: corpus += open(f, encoding="utf-8").read() + "\n"
    except UnicodeDecodeError: pass
words = set(re.findall(r"[A-Za-z_][A-Za-z0-9_]*", corpus))

texts = []
for name in ("diagrams.py", "system_design_fig.py", "code_flow_fig.py", "login_flow_fig.py"):    # every file that draws a figure
    tree = ast.parse(open(os.path.join(ROOT, "tools", name), encoding="utf-8").read())
    texts += [n.value for n in ast.walk(tree) if isinstance(n, ast.Constant) and isinstance(n.value, str) and len(n.value) > 2]

missing = {}
def need(kind, name, text):
    missing.setdefault((kind, name), text[:70])

for t in texts:
    for m in re.findall(r"\b[A-Za-z][A-Za-z0-9_\-]*\.(?:cs|py|sh|js|yml|csproj)\b", t):
        if m not in basenames: need("file", m, t)
    for m in re.findall(r"\b[A-Z][A-Z0-9]*(?:_[A-Z0-9]+)+\b", t):
        if m not in words: need("error code", m, t)
    for m in re.findall(r"\b[A-Z][a-z0-9]+(?:[A-Z][a-z0-9]*)+\b", t):
        if m not in OUTSIDE and m not in words: need("name", m, t)

sys.path.insert(0, os.path.join(ROOT, "tools"))
import code_flow_fig, login_flow_fig      # the code snippets in the code-flow pictures must be real lines of the source
for problem in code_flow_fig.verify() + login_flow_fig.verify(): missing[("code line", problem)] = ""

for (kind, name), where in sorted(missing.items()):
    print(f"MISSING {kind}: {name}   (in: {where!r})")
print(f"{len(texts)} diagram texts checked; {len(missing)} names not found")
sys.exit(1 if missing else 0)
