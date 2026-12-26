using System.Net;
using System.Text.RegularExpressions;

namespace KiwiHub;

/// <summary>Conversion HTML -> Markdown (descriptions CurseForge).</summary>
public static class HtmlToMarkdown
{
    public static string Convert(string? html)
    {
        if (string.IsNullOrWhiteSpace(html)) return "";
        var s = html;
        s = Regex.Replace(s, @"<(script|style)[^>]*>.*?</\1>", "", RegexOptions.Singleline | RegexOptions.IgnoreCase);
        s = Regex.Replace(s, @"<img\b[^>]*>", m =>
        {
            var src = Attr(m.Value, "src");
            var alt = Attr(m.Value, "alt");
            return src.Length > 0 ? $"\n\n![{alt}]({src})\n\n" : "";
        }, RegexOptions.IgnoreCase);
        s = Regex.Replace(s, @"<a\b[^>]*href\s*=\s*[""']([^""']+)[""'][^>]*>(.*?)</a>", m =>
        {
            var text = WebUtility.HtmlDecode(Regex.Replace(m.Groups[2].Value, "<[^>]+>", "")).Trim();
            var url = WebUtility.HtmlDecode(m.Groups[1].Value);
            return text.Length > 0 ? $"[{text}]({url})" : url;
        }, RegexOptions.IgnoreCase | RegexOptions.Singleline);

        for (int i = 1; i <= 4; i++)
        {
            var level = i;
            s = Regex.Replace(s, $@"<h{level}\b[^>]*>(.*?)</h{level}>", m => "\n\n" + new string('#', level) + " " + Clean(m.Groups[1].Value) + "\n\n", RegexOptions.IgnoreCase | RegexOptions.Singleline);
        }
        s = Regex.Replace(s, @"<li\b[^>]*>", "\n- ", RegexOptions.IgnoreCase);
        s = Regex.Replace(s, @"</li>", "\n", RegexOptions.IgnoreCase);
        s = Regex.Replace(s, @"<br\s*/?>", "\n", RegexOptions.IgnoreCase);
        s = Regex.Replace(s, @"</(p|div|section|article|tr|ul|ol|table)>", "\n\n", RegexOptions.IgnoreCase);
        s = Regex.Replace(s, @"<(hr)\b[^>]*>", "\n\n---\n\n", RegexOptions.IgnoreCase);
        s = Regex.Replace(s, @"<(strong|b)\b[^>]*>(.*?)</\1>", m => "**" + Clean(m.Groups[2].Value) + "**", RegexOptions.IgnoreCase | RegexOptions.Singleline);
        s = Regex.Replace(s, @"<(em|i)\b[^>]*>(.*?)</\1>", m => "*" + Clean(m.Groups[2].Value) + "*", RegexOptions.IgnoreCase | RegexOptions.Singleline);
        s = Regex.Replace(s, @"<code\b[^>]*>(.*?)</code>", m => "`" + Clean(m.Groups[1].Value) + "`", RegexOptions.IgnoreCase | RegexOptions.Singleline);
        s = Regex.Replace(s, @"<pre\b[^>]*>(.*?)</pre>", m => "\n\n```\n" + WebUtility.HtmlDecode(Regex.Replace(m.Groups[1].Value, "<[^>]+>", "")) + "\n```\n\n", RegexOptions.IgnoreCase | RegexOptions.Singleline);
        s = Regex.Replace(s, @"<[^>]+>", "");
        s = WebUtility.HtmlDecode(s);
        s = s.Replace("\r\n", "\n").Replace('\r', '\n').Replace('\u00a0', ' ');
        s = Regex.Replace(s, @"[ \t]+\n", "\n");
        s = Regex.Replace(s, @"\n{3,}", "\n\n");
        return s.Trim();

        static string Clean(string v) => WebUtility.HtmlDecode(Regex.Replace(v, "<[^>]+>", "")).Trim();
    }

    private static string Attr(string tag, string name)
    {
        var m = Regex.Match(tag, name + @"\s*=\s*[""']([^""']*)[""']", RegexOptions.IgnoreCase);
        return m.Success ? WebUtility.HtmlDecode(m.Groups[1].Value) : "";
    }
}
