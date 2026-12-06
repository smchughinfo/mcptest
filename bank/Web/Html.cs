using System.Net;
using Microsoft.AspNetCore.Antiforgery;

namespace Bank.Web;

/// <summary>Tiny HTML helpers: the bank's few pages are plain string templates, on purpose (nothing here needs a view engine).</summary>
public static class Html
{
    /// <summary>HTML-encode anything that came from a user or the database before putting it in a page.</summary>
    public static string Encode(string? s) => WebUtility.HtmlEncode(s ?? "");

    /// <summary>Hidden CSRF field every POST form must include.</summary>
    public static string AntiforgeryField(HttpContext c, IAntiforgery af)
    {
        var t = af.GetAndStoreTokens(c);
        return $"<input type=\"hidden\" name=\"{Encode(t.FormFieldName)}\" value=\"{Encode(t.RequestToken)}\">";
    }

    // ---- Styles ----
    private const string Styles = """
body{font:16px/1.5 system-ui,sans-serif;max-width:420px;margin:0 auto;padding:16px;background:#f4f6f8;color:#1a2330}
h1{font-size:1.3rem}.card{background:#fff;border:1px solid #d9dee5;border-radius:8px;padding:14px;margin:12px 0}
input{display:block;width:100%;padding:8px;margin:6px 0 12px;box-sizing:border-box;font-size:1rem}
button{padding:8px 14px;font-size:1rem}.err{color:#b00020}.dim{color:#5b6674;font-size:.85rem}
code{background:#eef1f4;padding:1px 4px;border-radius:4px;font-size:.8rem;word-break:break-all}
""";

    // ---- Page layout (every page goes through this) ----
    public static IResult Page(string title, string body) => Results.Content($$"""
<!doctype html><html lang="en"><head><meta charset="utf-8">
<meta name="viewport" content="width=device-width,initial-scale=1">
<title>{{title}} · Pretend Bank</title>
<style>{{Styles}}</style></head><body><h1>Pretend Bank</h1>{{body}}</body></html>
""", "text/html");
}
