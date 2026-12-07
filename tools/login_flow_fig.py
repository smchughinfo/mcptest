#!/usr/bin/env python3
"""Code-flow picture of the sign-in between the concierge portal (top row) and the bank (bottom row), as real, abridged code in
editor colours, in the order it runs. Same look and the same drift check as code_flow_fig.py: every code line must be real source.
    1 + 2  setup: the portal's bank settings and the bank's matching record of the portal (they must agree)
    3 -> 4 -> 5 -> 6  login: send the browser to the bank, password + one-time code, swap the code for tokens, keep them
diagrams.py puts it on the Diagrams tab; running this file writes a 1920x1080 PNG for the video:  python3 tools/login_flow_fig.py [folder]"""
import os, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import code_flow_fig as cf
from code_flow_fig import BG, GOLD, CREAM, GREY, BLUE, SANS, esc, box

BASE = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..")
cf.TYPES |= {"AuthenticationProperties", "OpenIdConnectDefaults", "IdentityConstants", "MemberSession", "ClaimsIdentity", "Results", "IResult", "HttpContext", "Uri", "TimeSpan"}
PORTAL, BANK = ("PORTAL", GOLD), ("BANK", BLUE)
TOP_Y, TOP_H, BOTTOM_Y = 100, 372, 508

# a line starting with ">>" is highlighted; a line that is just "…" stands for code left out
BOXES = [
    dict(n=1, x=40, y=TOP_Y, w=560, h=TOP_H, chip=PORTAL, file="SignIn.cs", sources=["portal/Auth/SignIn.cs"],
         caption="setup: the portal's settings for the bank",
         code=[".AddOpenIdConnect(o =>", "{", "    o.Authority = portal.BankIssuer;", ">>    o.ClientId = \"travel-portal\";", "    o.ClientSecret = portal.ClientSecret;",
               "    o.ResponseType = \"code\";", ">>    o.UsePkce = true;", "    …"],
         note="ASP.NET's handler runs the protocol from these."),
    dict(n=2, x=40, y=BOTTOM_Y, w=560, h=398, chip=BANK, file="DatabaseSeeder.cs · TokenServer.cs", sources=["bank/Startup/DatabaseSeeder.cs", "bank/Startup/TokenServer.cs"],
         caption="setup: the bank's record of the portal",
         code=[">>ClientId = \"travel-portal\",", "RedirectUris = { new Uri(", "    new Uri(portal), \"signin-oidc\") },", ">>Requirements = { Requirements.Features", ">>    .ProofKeyForCodeExchange },", "…",
               "o.AllowAuthorizationCodeFlow()", "    .AllowRefreshTokenFlow();", "o.SetAuthorizationCodeLifetime(", "    TimeSpan.FromMinutes(1));"],
         note="Client, redirect and PKCE must match box 1."),
    dict(n=3, x=680, y=TOP_Y, w=560, h=TOP_H, chip=PORTAL, file="PortalEndpoints.cs", sources=["portal/Endpoints/PortalEndpoints.cs"],
         caption="login: send the browser to the bank",
         code=["app.MapGet(\"/login\", () =>", ">>    Results.Challenge(", "        new AuthenticationProperties {", "            RedirectUri = \"/\" },", "        [OpenIdConnectDefaults.", "            AuthenticationScheme]));"],
         note="The handler redirects to the bank with a PKCE hash."),
    dict(n=4, x=680, y=BOTTOM_Y, w=560, h=448, chip=BANK, file="OAuthEndpoints.cs · AuthEndpoints.cs", sources=["bank/Endpoints/OAuthEndpoints.cs", "bank/Endpoints/AuthEndpoints.cs"],
         caption="login: password check, then a one-time code",
         code=["var login = await c.AuthenticateAsync(", "    IdentityConstants.ApplicationScheme);", "if (!login.Succeeded)", "    return Results.Challenge(", "        new AuthenticationProperties {", "            RedirectUri = back }, ...);", "…",
               ">>var result = await signIn.PasswordSignInAsync(", ">>    email, password, ...);", "…", "return await SignInResult(user,", "    request.GetScopes(), scopes);"],
         note="The password is typed only on the bank's page."),
    dict(n=5, x=1320, y=BOTTOM_Y, w=560, h=373, chip=BANK, file="OAuthEndpoints.cs", sources=["bank/Endpoints/OAuthEndpoints.cs"],
         caption="login: swap the code for tokens",
         code=["private static async Task<IResult> Exchange(", "    HttpContext c, ...)", "    // OpenIddict has already validated the code", "    // (or refresh token), the PKCE verifier,", "    // redirect_uri and client.",
               "    var result = await c.AuthenticateAsync(...);", "    var principal = result.Principal!;", "    …", ">>    return Results.SignIn(principal, ...);"],
         note="The portal's handler makes this call, server to server."),
    dict(n=6, x=1320, y=TOP_Y, w=560, h=TOP_H, chip=PORTAL, file="SignIn.cs", sources=["portal/Auth/SignIn.cs"],
         caption="login: keep the tokens, hand out a cookie",
         code=["o.Events.OnTokenValidated = context =>", "{", "    var reply = context.TokenEndpointResponse!;", ">>    var id = store.Add(new MemberSession", "    {", "        AccessToken = reply.AccessToken, ...",
               "    });", ">>    ((ClaimsIdentity)context.Principal!.Identity!)", ">>        .AddClaim(new Claim(SessionClaim, id));"],
         note="Tokens stay on the server; the cookie holds an id."),
]

def line(pts, dashed=False, both=False):
    p = " ".join(f"{a},{b}" for a, b in pts)
    dash = ' stroke-dasharray="9 7"' if dashed else ""
    start = ' marker-start="url(#lf)"' if both else ""
    return f'<polyline points="{p}" fill="none" stroke="{GOLD}" stroke-width="4" stroke-linejoin="round"{dash}{start} marker-end="url(#lf)"/>'

def svg():
    mid = lambda b: b["y"] + b["h"] // 2
    arrows = [line([(320, TOP_Y + TOP_H + 2), (320, BOTTOM_Y - 2)], dashed=True, both=True),     # 1 <-> 2: must match
              line([(960, TOP_Y + TOP_H + 2), (960, BOTTOM_Y - 2)]),                              # 3 -> 4
              line([(1242, 640), (1316, 640)]),                                                    # 4 -> 5
              line([(1600, BOTTOM_Y - 2), (1600, TOP_Y + TOP_H + 2)])]                            # 5 -> 6
    labels = (f'<text x="1262" y="628" font-size="17" fill="{GOLD}" font-family="{SANS}">code</text>'
              f'<text x="338" y="{BOTTOM_Y - 14}" font-size="17" fill="{GOLD}" font-family="{SANS}">must match</text>'
              f'<text x="978" y="{BOTTOM_Y - 14}" font-size="17" fill="{GOLD}" font-family="{SANS}">browser is redirected</text>'
              f'<text x="1618" y="{BOTTOM_Y - 14}" font-size="17" fill="{GOLD}" font-family="{SANS}">tokens go back</text>')
    foot = (f'<rect x="40" y="975" width="1840" height="54" rx="12" fill="{GOLD}" fill-opacity="0.10" stroke="{GOLD}" stroke-width="3"/>'
            f'<text x="68" y="1010" font-size="25" fill="{CREAM}" font-family="{SANS}">The portal never sees the password. The browser carries only a one-time code back, and the portal swaps it for tokens (box 5).</text>')
    return (f'<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 1920 1080" style="display:block;width:100%;min-width:1300px;height:auto" role="img" '
            f'aria-label="Code flow of signing in: the portal and the bank are configured to match; the portal sends the browser to the bank; the bank checks the password and issues a one-time code; the bank swaps the code for tokens; the portal keeps the tokens on the server and gives the browser a cookie">'
            f'<defs><marker id="lf" viewBox="0 0 10 10" refX="9" refY="5" markerWidth="11" markerHeight="11" orient="auto-start-reverse" markerUnits="userSpaceOnUse"><path d="M0,0 L10,5 L0,10 z" fill="{GOLD}"/></marker></defs>'
            f'<rect width="1920" height="1080" fill="{BG}"/>'
            f'<text x="40" y="62" font-size="38" font-weight="700" fill="{CREAM}" font-family="{SANS}">Logging in: the concierge portal and the bank, in code</text>'
            + "".join(box(b) for b in BOXES) + "".join(arrows) + labels + foot +
            f'<text x="40" y="1062" font-size="19" fill="{GREY}" font-family="{SANS}">Code is abridged: … marks lines left out. Every line shown is checked against the real source.</text></svg>')

def verify(): return cf.verify(BOXES, BASE)

class Figure:
    """What diagrams.py expects: something with render()."""
    def render(self): return svg()

def export(folder):
    from playwright.sync_api import sync_playwright
    os.makedirs(folder, exist_ok=True)
    path = os.path.join(folder, "login_flow.png")
    with sync_playwright() as p:
        b = p.chromium.launch(); page = b.new_page(viewport={"width": 1920, "height": 1080})
        page.set_content(f'<body style="margin:0;background:{BG}">{svg()}</body>'); page.screenshot(path=path); b.close()
    print("wrote", path)

if __name__ == "__main__":
    bad = verify()
    if bad: print("\n".join(bad)); sys.exit(1)
    export(sys.argv[1] if len(sys.argv) > 1 else "/mnt/c/Users/seanm/Desktop/mcptest-video")
