using System.Text;
using System.Text.RegularExpressions;

namespace StickyCheck;

/// <summary>
/// 解析便签的富文本存储格式，例如：
/// <c>\id=guid\b\l 2：00-5：30\b0 </c>
/// 令牌：\id=(guid) 段落/片段 id，\b \b0 粗体开关，\i \i0 斜体开关，\l \l0 列表标记开关。
/// </summary>
public static class NotesParser
{
    private static readonly Regex DigitNumberMarker =
        new(@"^\s*\d{1,2}\s*[、.．，,、:：)）](?!\d)", RegexOptions.Compiled);

    private static readonly Regex ChineseNumberMarker =
        new(@"^\s*[一二三四五六七八九十]{1,3}\s*[、.．，,、:：)）](?!\d)", RegexOptions.Compiled);

    private static readonly Regex BulletMarker =
        new(@"^\s*(?:[-*•·‧▪◦●○]|[①-⑳]|[⑴-⒇])\s*", RegexOptions.Compiled);

    private static readonly Regex CheckboxMarker =
        new(@"^\s*(?:\[\s*[xX ]?\s*\]|□|☐)", RegexOptions.Compiled);

    private static readonly Regex DoneMarker =
        new(@"^\s*[√✔✓☑✅]\s*", RegexOptions.Compiled);

    private static readonly Regex DoneSuffix =
        new(@"[（(【\[]\s*(?:已完成|完成|done|Done|DONE)\s*[）)】\]]\s*$", RegexOptions.Compiled);

    public static NoteCardModel Parse(string noteId, string theme, string rawText, long updatedAt,
                                     IReadOnlyDictionary<string, long> doneMap)
    {
        var lines = SplitAndTokenize(rawText);

        // 第一遍：分类
        var classified = new List<(RowModel Row, bool IsTodo)>();
        foreach (var line in lines)
        {
            if (line.Spans.Count == 0 || string.IsNullOrWhiteSpace(line.Plain)) continue;

            bool bold = line.Spans.Where(s => !string.IsNullOrWhiteSpace(s.Text)).All(s => s.Bold);
            bool isList = line.ListMarker;

            // 中文序号开头、加粗的短句 = 章节标题；但「1、」这类数字编号即使加粗也仍是待办
            bool isSectionTitle = ChineseNumberMarker.IsMatch(line.Plain)
                                  || (bold && line.Plain.Length <= 42 && !DigitNumberMarker.IsMatch(line.Plain));

            if (isSectionTitle && !BulletMarker.IsMatch(line.Plain) && !CheckboxMarker.IsMatch(line.Plain))
            {
                classified.Add((new HeaderRowModel { Spans = line.Spans, Plain = line.Plain }, false));
                continue;
            }

            bool marked = isList || DigitNumberMarker.IsMatch(line.Plain) || BulletMarker.IsMatch(line.Plain)
                          || CheckboxMarker.IsMatch(line.Plain) || DoneMarker.IsMatch(line.Plain);

            classified.Add((
                marked
                    ? new TodoRowModel { Spans = line.Spans, Plain = line.Plain }
                    : new DetailRowModel { Spans = line.Spans, Plain = line.Plain },
                marked));
        }

        // 没有明显标记的便签（例如一句提醒），把普通行也当成待办，避免整张便签看不见
        bool hasMarked = classified.Any(c => c.IsTodo);
        if (!hasMarked)
        {
            classified = classified
                .Select(c => c.IsTodo || c.Row is HeaderRowModel
                    ? c
                    : (new TodoRowModel { Spans = c.Row.Spans, Plain = c.Row.Plain }, true))
                .ToList();
        }

        string title = classified.OfType<(RowModel Row, bool IsTodo)>()
                                  .Select(c => c.Row)
                                  .OfType<HeaderRowModel>()
                                  .Select(h => h.Plain)
                                  .FirstOrDefault() ?? "";

        if (string.IsNullOrWhiteSpace(title))
        {
            title = classified.Select(c => c.Row.Plain).FirstOrDefault() ?? "未命名便签";
        }

        title = Truncate(title, 24);

        var rows = new List<RowModel>();
        var todos = new List<TodoRowModel>();
        string section = "";

        foreach (var (row, _) in classified)
        {
            if (row is HeaderRowModel h)
            {
                section = h.Plain;
                rows.Add(h);
                continue;
            }

            if (row is DetailRowModel d)
            {
                // 太长的正文字段截断，避免撑爆小窗
                rows.Add(Truncate(d, 140));
                continue;
            }

            var t = (TodoRowModel)row;
            string plain = t.Plain;
            bool doneByText = false;

            if (DoneMarker.IsMatch(plain))
            {
                doneByText = true;
                plain = DoneMarker.Replace(plain, "");
            }
            else if (CheckboxMarker.IsMatch(plain) && plain.TrimStart().StartsWith("["))
            {
                var m = CheckboxMarker.Match(plain);
                doneByText = m.Value.Contains('x') || m.Value.Contains('X');
                plain = plain[m.Length..];
            }

            if (DoneSuffix.IsMatch(plain))
            {
                doneByText = true;
                plain = DoneSuffix.Replace(plain, "");
            }

            plain = plain.Trim().TrimStart('-', '*', '•', '·').Trim();
            if (plain.Length == 0) continue;

            string key = KeyOf(noteId, plain);
            bool stored = doneMap.TryGetValue(key, out long doneAt);

            var todo = new TodoRowModel
            {
                Spans = TrimSpans(t.Spans, plain),
                Plain = plain,
                NoteId = noteId,
                NoteTitle = title,
                Section = section,
                Key = key,
                Done = stored || doneByText,
                DoneAt = stored ? doneAt : 0,
            };

            rows.Add(todo);
            todos.Add(todo);
        }

        return new NoteCardModel
        {
            Id = noteId,
            Title = title,
            Theme = theme,
            UpdatedAt = updatedAt,
            Rows = rows,
            Todos = todos,
        };
    }

    public static string KeyOf(string noteId, string plain)
    {
        string norm = Regex.Replace(plain, @"\s+", " ").Trim();
        return noteId + "|" + norm;
    }

    private sealed class ParsedLine
    {
        public List<TextSpan> Spans { get; init; } = new();
        public string Plain { get; init; } = "";
        public bool ListMarker { get; init; }
    }

    private static List<ParsedLine> SplitAndTokenize(string rawText)
    {
        var result = new List<ParsedLine>();
        foreach (string raw in rawText.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
        {
            result.Add(Tokenize(raw));
        }
        return result;
    }

    private static ParsedLine Tokenize(string line)
    {
        var spans = new List<TextSpan>();
        var plain = new StringBuilder();
        var buf = new StringBuilder();
        bool bold = false, italic = false, list = false;
        int i = 0;

        void Flush()
        {
            if (buf.Length == 0) return;
            spans.Add(new TextSpan { Text = buf.ToString(), Bold = bold, Italic = italic });
            plain.Append(buf);
            buf.Clear();
        }

        while (i < line.Length)
        {
            char c = line[i];
            if (c != '\\')
            {
                buf.Append(c);
                i++;
                continue;
            }

            // 转义的反斜杠
            if (i + 1 < line.Length && line[i + 1] == '\\')
            {
                buf.Append('\\');
                i += 2;
                continue;
            }

            int j = i + 1;
            while (j < line.Length && char.IsLetter(line[j])) j++;
            string name = line.Substring(i + 1, j - i - 1).ToLowerInvariant();
            int numStart = j;
            while (j < line.Length && char.IsDigit(line[j])) j++;
            string num = line.Substring(numStart, j - numStart);

            if (name == "id")
            {
                // \id=<guid>  —— 只跳过这段 id，后面的正文必须保留
                if (j < line.Length && line[j] == '=')
                {
                    int k = j + 1;
                    while (k < line.Length && (Uri.IsHexDigit(line[k]) || line[k] == '-')) k++;
                    i = k;
                }
                else
                {
                    i = j;
                }
                continue;
            }

            if (name.Length == 0)
            {
                buf.Append(c);
                i++;
                continue;
            }

            Flush();
            bool on = num != "0";
            switch (name)
            {
                case "b": bold = on; break;
                case "i": italic = on; break;
                case "l": list = on; break;
                case "u": break;   // 下划线：暂不渲染
                case "s": break;   // 删除线：由状态接管
                default: break;
            }
            i = j;
        }

        Flush();

        // 合并相邻同样式片段
        var merged = new List<TextSpan>();
        foreach (var s in spans)
        {
            if (s.Text.Length == 0) continue;
            if (merged.Count > 0 && merged[^1].Bold == s.Bold && merged[^1].Italic == s.Italic)
            {
                merged[^1] = new TextSpan { Text = merged[^1].Text + s.Text, Bold = s.Bold, Italic = s.Italic };
            }
            else merged.Add(s);
        }

        string joined = plain.ToString();
        return new ParsedLine
        {
            Spans = merged,
            Plain = joined.Trim(),
            ListMarker = list,
        };
    }

    /// <summary>按去除标记后的纯文本重建片段（去掉前缀编号/勾号，保留样式）。</summary>
    private static List<TextSpan> TrimSpans(List<TextSpan> spans, string newPlain)
    {
        if (spans.Count == 0) return new List<TextSpan> { new() { Text = newPlain } };

        var all = new List<TextSpan>();
        string concat = string.Concat(spans.Select(s => s.Text));
        int cut = concat.IndexOf(newPlain, StringComparison.Ordinal);
        if (cut < 0) return new List<TextSpan> { new() { Text = newPlain } };

        int pos = 0;
        foreach (var s in spans)
        {
            int start = pos, end = pos + s.Text.Length;
            pos = end;
            if (end <= cut) continue;
            int s0 = Math.Max(start, cut);
            int s1 = Math.Min(end, cut + newPlain.Length);
            if (s1 <= s0) continue;
            all.Add(new TextSpan { Text = s.Text[(s0 - start)..(s1 - start)], Bold = s.Bold, Italic = s.Italic });
        }
        return all.Count > 0 ? all : new List<TextSpan> { new() { Text = newPlain } };
    }

    private static DetailRowModel Truncate(DetailRowModel d, int max)
    {
        if (d.Plain.Length <= max) return d;
        return new DetailRowModel
        {
            Plain = d.Plain[..max] + "…",
            Spans = new List<TextSpan> { new() { Text = d.Plain[..max] + "…" } },
        };
    }

    private static string Truncate(string s, int max) => s.Length <= max ? s : s[..max] + "…";
}
