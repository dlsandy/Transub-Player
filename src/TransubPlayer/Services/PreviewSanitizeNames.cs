using System.Text.RegularExpressions;

namespace TransubPlayer.Services;

/// <summary>
/// Light-preview name-loop / kinship / address fixes.
/// Full stem tables come from release-only <see cref="ISanitizeNameTable"/>; OSS defaults empty.
/// </summary>
internal static class PreviewSanitizeNames
{
    private static IReadOnlyList<string> MultiLoopStems => ReleaseFeatures.NameTable.MultiLoopStems;
    private static IReadOnlyList<string> SingleLoopStems => ReleaseFeatures.NameTable.SingleLoopStems;

    private static IReadOnlyList<string> LoopTokens
        => MultiLoopStems
            .Concat(SingleLoopStems)
            .Distinct(StringComparer.Ordinal)
            .OrderByDescending(t => t.Length)
            .ThenBy(t => t, StringComparer.Ordinal)
            .ToArray();

    private static readonly Regex HonorificRe = new(@"(さん|くん|ちゃん|君|様|氏)", RegexOptions.Compiled);
    private static readonly Regex PunctOnlyRe = new(@"^[…⋅・.\s。！？!?～〜ー\-'""\u3000]*$", RegexOptions.Compiled);
    private static readonly Regex NameBareRe = new(@"[…⋅・.。！？!?\s～〜\-ー'""\u3000]+", RegexOptions.Compiled);
    private static readonly Regex MultiWs = new(@"[^\S\n]{2,}", RegexOptions.Compiled);
    private static readonly Regex TrailingHonorific = new(
        @"(?:同学|小姐|先生|桑|君|酱|大人|老师)$", RegexOptions.Compiled);

    /// <summary>ASR / display: strip Whisper name loops using configured stems.</summary>
    public static string StripNameLoops(string text)
    {
        var raw = text ?? "";
        var cur = raw;
        var stripped = false;
        foreach (var tok in LoopTokens)
        {
            var esc = Regex.Escape(tok);
            var consec = new Regex($@"(?:{esc}){{2,}}");
            if (consec.IsMatch(cur))
            {
                stripped = true;
                cur = consec.Replace(cur, "");
            }

            var ellipsis = new Regex($@"(?:{esc})(?:\s*[…⋅・.。]{{1,6}}\s*(?:{esc}))+");
            if (ellipsis.IsMatch(cur))
            {
                stripped = true;
                cur = ellipsis.Replace(cur, "");
            }

            var spaced = new Regex($@"(?:{esc})(?:[ \t\u3000]+(?:{esc})){{2,}}");
            if (spaced.IsMatch(cur))
            {
                stripped = true;
                cur = spaced.Replace(cur, "");
            }
        }

        cur = MultiWs.Replace(cur, " ").Trim();
        if (stripped)
        {
            cur = Regex.Replace(cur, @"^[…⋅・.。～〜ー\s\-]+|[…⋅・.。～〜ー\s\-]+$", "").Trim();
            if (PunctOnlyRe.IsMatch(cur))
                cur = "";
        }

        if (IsNameOnlyDebris(cur) && !HonorificRe.IsMatch(raw))
            cur = "";

        return cur;
    }

    public static bool IsNameOnlyDebris(string? text)
    {
        var bare = NameBareRe.Replace((text ?? "").Trim(), "");
        if (bare.Length == 0 || bare.Length > 4) return false;
        return MultiLoopStems.Contains(bare, StringComparer.Ordinal)
               || SingleLoopStems.Contains(bare, StringComparer.Ordinal);
    }

    /// <summary>
    /// ZH MT: drop multi-char pollution stems not justified by JA source; collapse justified loops.
    /// </summary>
    public static string StripUnjustifiedPollutionNames(string text, string source)
    {
        var raw = text ?? "";
        var cur = raw;
        var touched = false;
        var loopStrippedSrc = StripNameLoops(source ?? "");

        foreach (var stem in MultiLoopStems)
        {
            if (!cur.Contains(stem, StringComparison.Ordinal)) continue;
            var esc = Regex.Escape(stem);
            if (!SourceJustifiesZhName(stem, source ?? "", loopStrippedSrc))
            {
                var re = new Regex($@"{esc}(?:同学|小姐|先生|桑|君|酱|大人|老师)?");
                var next = re.Replace(cur, "");
                if (next != cur)
                {
                    touched = true;
                    cur = next;
                }
            }
            else
            {
                var next = Regex.Replace(cur, $@"(?:{esc}){{2,}}", stem);
                next = Regex.Replace(next, $@"({esc})(?:\s*[…⋅・.。]{{1,6}}\s*(?:{esc}))+", "$1");
                if (next != cur)
                {
                    touched = true;
                    cur = next;
                }
            }
        }

        foreach (var stem in SingleLoopStems)
        {
            if (!cur.Contains(stem, StringComparison.Ordinal)) continue;
            if (SourceJustifiesZhName(stem, source ?? "", loopStrippedSrc)) continue;
            var esc = Regex.Escape(stem);
            if (Regex.IsMatch(cur.Trim(), $@"^[\s…⋅・.。！？!?～〜\-]*{esc}[\s…⋅・.。！？!?～〜\-]*$"))
            {
                touched = true;
                cur = "";
                break;
            }

            var next = Regex.Replace(cur, $@"(?:{esc}){{2,}}", "");
            next = Regex.Replace(next, $@"(?:{esc})(?:\s*[…⋅・.。]{{1,6}}\s*(?:{esc}))+", "");
            if (next != cur)
            {
                touched = true;
                cur = next;
            }
        }

        cur = MultiWs.Replace(cur, " ").Trim();
        if (touched)
        {
            if (!Regex.IsMatch(cur, @"^(?:哈啊?|啊+|嗯+|唔+|呼+|呜+|哦+|噢+)[…·.。]*$"))
                cur = Regex.Replace(cur, @"^[…⋅・.。～〜\s\-]+|[…⋅・.。～〜\s\-]+$", "").Trim();
            if (PunctOnlyRe.IsMatch(cur)) cur = "";
        }

        return cur;
    }

    /// <summary>Kinship / address mistranslations (轻量 port of fixKinship + BUILTIN_ADDRESS).</summary>
    public static string FixKinshipAndAddress(string text, string source)
    {
        var cur = text ?? "";
        var src = source ?? "";

        cur = cur.Replace("小姐小姐", "小姐", StringComparison.Ordinal);
        cur = cur.Replace("先生先生", "先生", StringComparison.Ordinal);

        if (Regex.IsMatch(src, @"お母|かあさん|母さん") || src.TrimStart().StartsWith("お母さん", StringComparison.Ordinal))
        {
            cur = cur.Replace("母小姐", "妈妈", StringComparison.Ordinal);
            cur = cur.Replace("妈妈小姐", "妈妈", StringComparison.Ordinal);
        }

        if (Regex.IsMatch(src, @"お父|とうさん|父さん") || src.TrimStart().StartsWith("お父さん", StringComparison.Ordinal))
        {
            cur = cur.Replace("父小姐", "爸爸", StringComparison.Ordinal);
            cur = cur.Replace("爸爸小姐", "爸爸", StringComparison.Ordinal);
        }

        if (Regex.IsMatch(src, @"奥さん|おくさん"))
        {
            cur = cur.Replace("旦那小姐", "太太", StringComparison.Ordinal);
            cur = cur.Replace("亲爱的奥小姐", "太太", StringComparison.Ordinal);
            cur = cur.Replace("奥小姐", "太太", StringComparison.Ordinal);
            cur = Regex.Replace(cur, @"(太太)(?:\s*\1)+", "$1");
        }
        else if (cur.Contains("旦那小姐", StringComparison.Ordinal)
                 && (Regex.IsMatch(src, @"旦那|だんな") || !Regex.IsMatch(src, @"奥さん|おくさん")))
        {
            cur = cur.Replace("旦那小姐", "老公", StringComparison.Ordinal);
            cur = Regex.Replace(cur, @"(老公)(?:\s*\1)+", "$1");
        }

        if (cur.Contains("奥小姐", StringComparison.Ordinal)
            && !src.Contains("奥小姐", StringComparison.Ordinal)
            && !Regex.IsMatch(src, @"お兄|お姉|姉さん|兄さん"))
        {
            cur = cur.Replace("亲爱的奥小姐", "太太", StringComparison.Ordinal);
            cur = cur.Replace("奥小姐", "太太", StringComparison.Ordinal);
            cur = Regex.Replace(cur, @"(太太)(?:\s*\1)+", "$1");
        }

        if (Regex.IsMatch(src, @"おばあちゃん|祖母"))
            cur = Regex.Replace(cur, @"祖母小姐|外婆小姐|奶奶小姐", m => m.Value.Replace("小姐", "", StringComparison.Ordinal));
        if (Regex.IsMatch(src, @"おじいちゃん|祖父"))
            cur = Regex.Replace(cur, @"祖父小姐|外公小姐|爷爷小姐", m => m.Value.Replace("小姐", "", StringComparison.Ordinal));

        if (Regex.IsMatch(src, @"お兄|兄さん") && !Regex.IsMatch(src, @"奥さん|おくさん"))
        {
            cur = cur.Replace("亲爱的奥小姐", "哥哥", StringComparison.Ordinal);
            cur = cur.Replace("奥小姐", "哥哥", StringComparison.Ordinal);
            cur = cur.Replace("兄小姐", "哥哥", StringComparison.Ordinal);
        }

        if (Regex.IsMatch(src, @"お姉|姉さん"))
        {
            cur = cur.Replace("姉小姐", "姐姐", StringComparison.Ordinal);
            cur = cur.Replace("姐小姐", "姐姐", StringComparison.Ordinal);
        }

        cur = Regex.Replace(cur, @"到的(?=[\u4e00-\u9fffぁ-んァ-ンー]{1,6}(?:小姐|先生|同学|桑|君|酱)?)", "");

        if (cur.Contains("旦那小姐", StringComparison.Ordinal))
            cur = cur.Replace("旦那小姐", "老公", StringComparison.Ordinal);

        return cur;
    }

    private static bool SourceJustifiesZhName(string stem, string source, string loopStrippedSrc)
    {
        var s = TrailingHonorific.Replace((stem ?? "").Trim(), "");
        if (s.Length == 0) return false;

        var srcN = NormalizePersonStem(loopStrippedSrc);
        var stemN = NormalizePersonStem(s);
        var nameOnly = IsNameOnlyDebris(loopStrippedSrc);

        if (!nameOnly && (srcN.Contains(stemN, StringComparison.Ordinal)
                          || srcN.Contains(NormalizePersonStem(stem ?? ""), StringComparison.Ordinal)))
            return true;

        if (Regex.IsMatch(source, Regex.Escape(s) + @"(?:さん|ちゃん|くん|君|様)"))
            return true;

        return false;
    }

    private static string NormalizePersonStem(string text)
        => (text ?? "")
            .Replace("倉", "仓", StringComparison.Ordinal)
            .Replace("黒", "黑", StringComparison.Ordinal)
            .Replace("桜", "樱", StringComparison.Ordinal)
            .Replace("実", "实", StringComparison.Ordinal)
            .Replace("絵", "绘", StringComparison.Ordinal)
            .Replace("恵", "惠", StringComparison.Ordinal);
}
