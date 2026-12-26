using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

namespace KiwiHub;

/// <summary>Rendu Markdown sombre dans un RichTextBox : titres, gras, listes, liens, code et images en cache.</summary>
public sealed class MarkdownView : Control
{
    private readonly RichTextBox _rtb = new();
    private CancellationTokenSource? _cts;
    private int _version;

    private enum BlockKind { Paragraph, Heading, Bullet, Numbered, Quote, Code, Image, Hr, Table }

    private sealed class Block
    {
        public BlockKind Kind;
        public string Text = "";
        public string Url = "";
        public int Level;
    }

    private static readonly Regex InlineRegex = new(
        @"(?<badge>\[!\[(?<balt>[^\]]*)\]\([^)]*\)\]\((?<burl>[^)\s]+)\))" +
        @"|!\[(?<ialt>[^\]]*)\]\((?<iurl>[^)\s]+)(?:\s+""[^""]*"")?\)" +
        @"|\[(?<llabel>[^\]]+)\]\((?<lurl>[^)\s]+)(?:\s+""[^""]*"")?\)" +
        @"|\*\*(?<bold1>.+?)\*\*|__(?<bold2>.+?)__|~~(?<strike>.+?)~~|`(?<code>[^`\n]+)`|\*(?<ital1>[^*\n]+)\*|(?<!\w)_(?<ital2>[^_\n]+)_(?!\w)",
        RegexOptions.Compiled);

    private const string RtfHeader =
        @"{\rtf1\ansi\ansicpg1252\deff0{\fonttbl{\f0\fnil Segoe UI;}{\f1\fnil\b Segoe UI Semibold;}{\f2\fmodern Consolas;}}" +
        @"{\colortbl ;\red242\green244\blue248;\red154\green163\blue178;\red255\green210\blue63;\red124\green196\blue255;\red203\green211\blue224;\red46\green52\blue64;\red38\green43\blue53;\red232\green134\blue46;}" +
        @"\viewkind4\uc1\pard\cf1\f0\fs19 ";

    public MarkdownView()
    {
        BackColor = Theme.Panel;
        _rtb.Dock = DockStyle.Fill;
        _rtb.BorderStyle = BorderStyle.None;
        _rtb.BackColor = Theme.Panel;
        _rtb.ForeColor = Theme.Text;
        _rtb.ReadOnly = true;
        _rtb.DetectUrls = true;
        _rtb.WordWrap = true;
        _rtb.ScrollBars = RichTextBoxScrollBars.Vertical;
        _rtb.Font = new Font("Segoe UI", 9.5f);
        _rtb.ShortcutsEnabled = true;
        _rtb.LinkClicked += OnLinkClicked;
        _rtb.HandleCreated += (_, _) =>
        {
            try { NativeTheme.SetWindowTheme(_rtb.Handle, "DarkMode_Explorer", "ScrollBar"); } catch { }
        };
        Controls.Add(_rtb);
    }

    private void OnLinkClicked(object? sender, LinkClickedEventArgs e)
    {
        var url = e.LinkText ?? "";
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp)) return;
        try { Process.Start(new ProcessStartInfo { FileName = uri.AbsoluteUri, UseShellExecute = true }); }
        catch (Exception ex) { AppPaths.Log("Ouverture lien impossible : " + ex.Message); }
    }

    private void Cancel()
    {
        try { _cts?.Cancel(); } catch { }
        _cts?.Dispose();
        _cts = null;
    }

    public void Clear(string text = "")
    {
        Cancel();
        _version++;
        _rtb.Text = text;
    }

    public async Task LoadAsync(Func<CancellationToken, Task<string>> loader, string loadingText = "Chargement de la description…")
    {
        Cancel();
        _cts = new CancellationTokenSource();
        var token = _cts.Token;
        int version = ++_version;
        _rtb.Text = loadingText;
        try
        {
            var markdown = await loader(token);
            if (version != _version || token.IsCancellationRequested || IsDisposed) return;
            await RenderInternalAsync(markdown ?? "", version, token);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            if (version == _version && !IsDisposed)
            {
                AppPaths.Log("Rendu description : " + ex.Message);
                _rtb.Text = "Description indisponible : " + ex.Message;
            }
        }
    }

    private Task RenderInternalAsync(string markdown, int version, CancellationToken token)
    {
        var blocks = ParseBlocks(markdown);
        var sb = new StringBuilder(RtfHeader);
        for (int i = 0; i < blocks.Count; i++)
        {
            var b = blocks[i];
            switch (b.Kind)
            {
                case BlockKind.Heading:
                    int fs = b.Level <= 1 ? 32 : b.Level == 2 ? 27 : b.Level == 3 ? 23 : 21;
                    string color = b.Level <= 2 ? @"\cf3" : @"\cf1";
                    sb.Append(@"\pard\sb160\sa90\keepn\b\f1").Append(color).Append(@"\fs").Append(fs).Append(' ').Append(Inline(b.Text)).Append(@"\b0\par").Append('\n');
                    break;
                case BlockKind.Bullet:
                    sb.Append(@"\pard\li340\fi-180\sa50\sl250\slmult1\cf1\f0\b0\i0\fs19 \u8226?\tab ").Append(Inline(b.Text)).Append(@"\par").Append('\n');
                    break;
                case BlockKind.Numbered:
                    sb.Append(@"\pard\li340\fi-200\sa50\sl250\slmult1\cf1\f0\b0\i0\fs19 ").Append(b.Level).Append(@".\tab ").Append(Inline(b.Text)).Append(@"\par").Append('\n');
                    break;
                case BlockKind.Quote:
                    sb.Append(@"\pard\li260\ri140\sa80\sl250\slmult1\cf2\f0\b0\i\fs19 ").Append(Inline(b.Text)).Append(@"\i0\par").Append('\n');
                    break;
                case BlockKind.Code:
                    sb.Append(@"\pard\li120\ri120\sa0\sl230\slmult1\cf5\highlight7\f2\b0\i0\fs17 ");
                    sb.Append(string.Join(@"\line ", b.Text.Replace("\r", "").Split('\n').Select(EscapeRtf)));
                    sb.Append(@"\highlight0\f0\fs19\par\pard\sa80\fs4\par").Append('\n');
                    break;
                case BlockKind.Hr:
                    sb.Append(@"\pard\brdrb\brdrs\brdrw10\brdrcf6\sa120\fs4\par").Append('\n');
                    break;
                case BlockKind.Table:
                    sb.Append(@"\pard\sa70\sl250\slmult1\cf5\f0\b0\i0\fs18 ").Append(Inline(b.Text)).Append(@"\par").Append('\n');
                    break;
                case BlockKind.Image:
                    // Les captures sont affichees par la galerie (ImageGallery), pas dans le texte.
                    break;
                default:
                    if (string.IsNullOrWhiteSpace(b.Text)) break;
                    sb.Append(@"\pard\sa100\sl270\slmult1\cf1\f0\b0\i0\fs19 ").Append(Inline(b.Text)).Append(@"\par").Append('\n');
                    break;
            }
        }
        sb.Append('}');

        try
        {
            _rtb.Rtf = sb.ToString();
            _rtb.Select(0, 0);
            _rtb.ScrollToCaret();
        }
        catch (Exception ex)
        {
            AppPaths.Log("RTF description invalide, repli texte : " + ex.Message);
            _rtb.Text = StripMarkdown(markdown);
        }
        return Task.CompletedTask;
    }

    private static string StripMarkdown(string md) =>
        Regex.Replace(Regex.Replace(md, @"!\[([^\]]*)\]\([^)]+\)", "[Image : $1]"), @"[#*`>_~]", "");

    private static List<Block> ParseBlocks(string markdown)
    {
        var md = (markdown ?? "").Replace("\r\n", "\n").Replace('\r', '\n').Replace("\t", "    ");
        // Images HTML -> markdown, <br> -> saut de ligne, autres balises retirees.
        md = Regex.Replace(md, @"<img\b[^>]*?src\s*=\s*[""']([^""']+)[""'][^>]*>", m =>
        {
            var tag = m.Value;
            var alt = Regex.Match(tag, @"alt\s*=\s*[""']([^""']*)[""']", RegexOptions.IgnoreCase);
            return "\n\n![" + (alt.Success ? alt.Groups[1].Value : "") + "](" + m.Groups[1].Value + ")\n\n";
        }, RegexOptions.IgnoreCase);
        md = Regex.Replace(md, @"<br\s*/?>", "\n", RegexOptions.IgnoreCase);
        md = Regex.Replace(md, @"</(p|div|h[1-6]|li|tr)>", "\n", RegexOptions.IgnoreCase);
        md = Regex.Replace(md, @"<[^>]+>", "");

        var lines = md.Split('\n');
        var blocks = new List<Block>();
        var para = new List<string>();
        int i = 0;

        void FlushPara()
        {
            if (para.Count == 0) return;
            var text = string.Join(" ", para.Select(l => l.Trim())).Trim();
            para.Clear();
            if (text.Length > 0) blocks.Add(new Block { Kind = BlockKind.Paragraph, Text = text });
        }

        while (i < lines.Length)
        {
            var raw = lines[i];
            var line = raw.TrimEnd();
            var trim = line.TrimStart();

            var fence = Regex.Match(trim, @"^(`{3,}|~{3,})");
            if (fence.Success)
            {
                FlushPara();
                var marker = fence.Groups[1].Value[0];
                var code = new List<string>();
                i++;
                while (i < lines.Length && !Regex.IsMatch(lines[i].TrimStart(), "^" + Regex.Escape(marker.ToString()) + @"{3,}")) { code.Add(lines[i]); i++; }
                i++;
                blocks.Add(new Block { Kind = BlockKind.Code, Text = string.Join("\n", code) });
                continue;
            }

            if (trim.Length == 0) { FlushPara(); i++; continue; }

            var heading = Regex.Match(trim, @"^(#{1,6})\s+(.*?)\s*#*\s*$");
            if (heading.Success)
            {
                FlushPara();
                blocks.Add(new Block { Kind = BlockKind.Heading, Level = heading.Groups[1].Value.Length, Text = heading.Groups[2].Value });
                i++; continue;
            }

            if (Regex.IsMatch(trim, @"^((\*\s*){3,}|(-\s*){3,}|(_\s*){3,})$"))
            {
                FlushPara(); blocks.Add(new Block { Kind = BlockKind.Hr }); i++; continue;
            }

            var img = Regex.Match(trim, @"^!\[([^\]]*)\]\(\s*([^)\s]+)(?:\s+""[^""]*"")?\s*\)$");
            if (img.Success)
            {
                FlushPara();
                blocks.Add(new Block { Kind = BlockKind.Image, Text = img.Groups[1].Value, Url = img.Groups[2].Value });
                i++; continue;
            }

            if (trim.StartsWith("|") && trim.Count(c => c == '|') >= 2)
            {
                FlushPara();
                var rows = new List<string>();
                while (i < lines.Length && lines[i].TrimStart().StartsWith("|"))
                {
                    var row = lines[i].Trim();
                    if (!Regex.IsMatch(row, @"^[\|\s:\-]+$"))
                    {
                        var cells = row.Trim('|').Split('|').Select(c => c.Trim()).Where(c => c.Length > 0);
                        rows.Add(string.Join("  ·  ", cells));
                    }
                    i++;
                }
                if (rows.Count > 0) blocks.Add(new Block { Kind = BlockKind.Table, Text = string.Join("\n", rows) });
                continue;
            }

            var bullet = Regex.Match(trim, @"^[-*+]\s+(.*)$");
            if (bullet.Success)
            {
                FlushPara();
                blocks.Add(new Block { Kind = BlockKind.Bullet, Text = bullet.Groups[1].Value });
                i++; continue;
            }

            var numbered = Regex.Match(trim, @"^(\d+)[.)]\s+(.*)$");
            if (numbered.Success)
            {
                FlushPara();
                blocks.Add(new Block { Kind = BlockKind.Numbered, Level = int.Parse(numbered.Groups[1].Value), Text = numbered.Groups[2].Value });
                i++; continue;
            }

            if (trim.StartsWith(">"))
            {
                FlushPara();
                blocks.Add(new Block { Kind = BlockKind.Quote, Text = trim[1..].TrimStart() });
                i++; continue;
            }

            para.Add(line);
            i++;
        }
        FlushPara();
        return blocks;
    }

    private static string Inline(string text, int depth = 0)
    {
        if (depth > 4) return EscapeRtf(text);
        var sb = new StringBuilder();
        int pos = 0;
        foreach (Match m in InlineRegex.Matches(text))
        {
            if (m.Index > pos) sb.Append(EscapeRtf(text[pos..m.Index]));
            if (m.Groups["balt"].Success)
            {
                // Badge cliquable : [![alt](image)](lien) -> lien portant sur le texte alt.
                var burl = SanitizeUrl(m.Groups["burl"].Value);
                var alt = EscapeRtf(m.Groups["balt"].Value);
                if (burl.Length > 0) sb.Append(@"{\field{\*\fldinst{HYPERLINK """).Append(burl).Append(@"""} }{\fldrslt{\cf4\ul ").Append(alt).Append(@"}}}");
                else sb.Append(alt);
            }
            else if (m.Groups["ialt"].Success)
            {
                // Image en ligne (souvent un badge) : texte simple, pas de champ imbrique.
                sb.Append(EscapeRtf("[Image : " + m.Groups["ialt"].Value + "]"));
            }
            else if (m.Groups["lurl"].Success)
            {
                var url = SanitizeUrl(m.Groups["lurl"].Value);
                var rawLabel = m.Groups["llabel"].Value;
                var badge = Regex.Match(rawLabel, @"^!\[([^\]]*)\]\([^)]*\)$");
                var label = badge.Success ? EscapeRtf(badge.Groups[1].Value) : Inline(rawLabel, depth + 1);
                if (url.Length > 0) sb.Append(@"{\field{\*\fldinst{HYPERLINK """).Append(url).Append(@"""} }{\fldrslt{\cf4\ul ").Append(label).Append(@"}}}");
                else sb.Append(label);
            }
            else if (m.Groups["bold1"].Success) sb.Append(@"{\b ").Append(Inline(m.Groups["bold1"].Value, depth + 1)).Append('}');
            else if (m.Groups["bold2"].Success) sb.Append(@"{\b ").Append(Inline(m.Groups["bold2"].Value, depth + 1)).Append('}');
            else if (m.Groups["strike"].Success) sb.Append(@"{\strike ").Append(Inline(m.Groups["strike"].Value, depth + 1)).Append('}');
            else if (m.Groups["code"].Success) sb.Append(@"{\f2\cf4 ").Append(EscapeRtf(m.Groups["code"].Value)).Append('}');
            else if (m.Groups["ital1"].Success) sb.Append(@"{\i ").Append(Inline(m.Groups["ital1"].Value, depth + 1)).Append('}');
            else if (m.Groups["ital2"].Success) sb.Append(@"{\i ").Append(Inline(m.Groups["ital2"].Value, depth + 1)).Append('}');
            pos = m.Index + m.Length;
        }
        if (pos < text.Length) sb.Append(EscapeRtf(text[pos..]));
        return sb.ToString();
    }

    private static string LinkField(string url, string label) =>
        @"{\field{\*\fldinst{HYPERLINK """ + url + @"""} }{\fldrslt{\cf4\ul " + EscapeRtf(label) + "}}}";

    private static string SanitizeUrl(string raw)
    {
        if (!Uri.TryCreate(raw, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp)) return "";
        return uri.AbsoluteUri.Replace("\\", "%5C").Replace("{", "%7B").Replace("}", "%7D").Replace("\"", "%22");
    }

    private static string EscapeRtf(string text)
    {
        var sb = new StringBuilder(text.Length + 16);
        foreach (var c in text)
        {
            switch (c)
            {
                case '\\': sb.Append(@"\\"); break;
                case '{': sb.Append(@"\{"); break;
                case '}': sb.Append(@"\}"); break;
                case '\n': sb.Append(@"\line "); break;
                case '\t': sb.Append(@"\tab "); break;
                default:
                    if (c >= 32 && c <= 126) sb.Append(c);
                    else sb.Append(@"\u").Append((short)c).Append('?');
                    break;
            }
        }
        return sb.ToString();
    }
}
