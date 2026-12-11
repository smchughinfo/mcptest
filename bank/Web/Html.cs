using System.Net;
using System.Reflection;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Antiforgery;

namespace Bank.Web;

/// <summary>
/// Serves the bank's pages from the real .html files in Web/Pages (built into the app). A page marks its blanks {{likeThis}};
/// every value filled into a blank is HTML-encoded, so nothing typed by a user or read from the database can become markup.
/// No view engine on purpose: five small pages need none.
/// </summary>
public static partial class Html
{
    public static IResult Page(string title, string page, params (string Name, string? Value)[] blanks)
    {
        var values = blanks.ToDictionary(b => b.Name, b => WebUtility.HtmlEncode(b.Value ?? ""));
        var content = Fill(page, values);
        var whole = Fill("layout", new() { ["title"] = WebUtility.HtmlEncode(title), ["content"] = content });
        return Results.Content(whole, "text/html");
    }

    /// <summary>The two blanks of the hidden CSRF field that every POST form includes.</summary>
    public static (string, string?)[] Antiforgery(HttpContext c, IAntiforgery af)
    {
        var t = af.GetAndStoreTokens(c);
        return [("antiforgeryName", t.FormFieldName), ("antiforgeryToken", t.RequestToken)];
    }

    // One pass over the file, so a value that happens to contain {{...}} is never filled in again. A blank with no value is a bug and throws.
    private static string Fill(string page, Dictionary<string, string> values) => Blank().Replace(Read(page), m => values[m.Groups[1].Value]);

    private static string Read(string page)
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(page + ".html")
                           ?? throw new InvalidOperationException($"the page {page}.html is missing from the build");
        return new StreamReader(stream).ReadToEnd();
    }

    [GeneratedRegex(@"\{\{(\w+)\}\}")]
    private static partial Regex Blank();
}
