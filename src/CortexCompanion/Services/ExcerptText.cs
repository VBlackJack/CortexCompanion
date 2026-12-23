// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using System.Text;
using System.Text.RegularExpressions;

namespace CortexCompanion.Services;

/// <summary>Removes Markdown and HTML signs from an excerpt, keeping its words.</summary>
public static partial class ExcerptText
{
    private const int MatchTimeoutMilliseconds = 500;
    private const char CodeMarker = '\u0001';
    private const string CellSeparator = " - ";

    /// <summary>Returns the excerpt as plain text. It never throws.</summary>
    /// <remarks>
    /// Only signs, link and image addresses, HTML tags, the language word of a code fence and
    /// the dash row of a table go away. The content of a code block is left as written.
    /// </remarks>
    public static string ToPlain(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        try
        {
            return Convert(text);
        }
        catch (RegexMatchTimeoutException)
        {
            return text;
        }
    }

    private static string Convert(string text)
    {
        string newLine = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        string[] lines = text.Split('\n').Select(line => line.TrimEnd('\r')).ToArray();
        bool[] tableRows = FindTableRows(lines);
        List<string> plain = [];
        string fence = string.Empty;
        for (int index = 0; index < lines.Length; index++)
        {
            string line = lines[index];
            Match marker = FenceLine().Match(line);
            if (fence.Length > 0)
            {
                if (marker.Success && marker.Groups["info"].Value.Length == 0 &&
                    marker.Groups["fence"].Value.StartsWith(fence, StringComparison.Ordinal))
                {
                    fence = string.Empty;
                }
                else
                {
                    plain.Add(line);
                }
            }
            else if (marker.Success)
            {
                fence = marker.Groups["fence"].Value;
            }
            else if (!(tableRows[index] && DelimiterRow().IsMatch(line)) &&
                !ThematicBreak().IsMatch(line) && !LinkDefinition().IsMatch(line))
            {
                string cleaned = CleanLine(line, tableRows[index]);
                bool isBlank = string.IsNullOrWhiteSpace(cleaned);
                if (!isBlank || plain.Count == 0 || !string.IsNullOrWhiteSpace(plain[^1]))
                {
                    plain.Add(cleaned);
                }
            }
        }

        return string.Join(newLine, plain);
    }

    // A table is announced by its leading pipe, or by the dash row under its titles.
    private static bool[] FindTableRows(string[] lines)
    {
        bool[] rows = new bool[lines.Length];
        for (int index = 0; index < lines.Length; index++)
        {
            string line = Quote().Replace(lines[index], string.Empty);
            if (line.TrimStart().StartsWith('|'))
            {
                rows[index] = true;
            }

            if (index > 0 && line.Contains('|', StringComparison.Ordinal) && DelimiterRow().IsMatch(line) &&
                lines[index - 1].Contains('|', StringComparison.Ordinal))
            {
                rows[index - 1] = true;
                for (int row = index; row < lines.Length && lines[row].Contains('|', StringComparison.Ordinal); row++)
                {
                    rows[row] = true;
                }
            }
        }

        return rows;
    }

    private static string CleanLine(string line, bool isTableRow)
    {
        string result = Quote().Replace(line, string.Empty);
        Match heading = Heading().Match(result);
        if (heading.Success)
        {
            result = ClosingHashes().Replace(result[heading.Length..], string.Empty);
        }

        result = Bullet().Replace(result, "${indent}- ");

        // Code spans are set aside first: what they hold is not Markdown.
        List<string> code = [];
        result = CodeSpan().Replace(result, match =>
        {
            code.Add(match.Groups["code"].Value);
            return $"{CodeMarker}{code.Count - 1}{CodeMarker}";
        });

        result = Image().Replace(result, "${text}");
        result = Link().Replace(result, "${text}");
        result = ReferenceLink().Replace(result, "${text}");
        result = WikiLink().Replace(result, "${text}");
        result = AutoLink().Replace(result, "${address}");
        result = HtmlComment().Replace(result, string.Empty);
        result = BreakingTag().Replace(result, " ");
        result = InlineTag().Replace(result, string.Empty);
        result = StrongStars().Replace(result, "${text}");
        result = StrongUnderscores().Replace(result, "${text}");
        result = Struck().Replace(result, "${text}");
        result = EmphasisStar().Replace(result, "${text}");
        result = EmphasisUnderscore().Replace(result, "${text}");
        if (isTableRow)
        {
            result = JoinCells(result);
        }

        for (int index = code.Count - 1; index >= 0; index--)
        {
            result = result.Replace($"{CodeMarker}{index}{CodeMarker}", code[index], StringComparison.Ordinal);
        }

        return result;
    }

    private static string JoinCells(string row)
    {
        StringBuilder joined = new();
        foreach (string cell in CellBorder().Split(row))
        {
            string value = cell.Trim().Replace("\\|", "|", StringComparison.Ordinal);
            if (value.Length == 0)
            {
                continue;
            }

            if (joined.Length > 0)
            {
                joined.Append(CellSeparator);
            }

            joined.Append(value);
        }

        return joined.ToString();
    }

    [GeneratedRegex(@"^\s*(?<fence>`{3,}|~{3,})\s*(?<info>[^`]*?)\s*$", RegexOptions.None, MatchTimeoutMilliseconds)]
    private static partial Regex FenceLine();

    [GeneratedRegex(@"^\s*\|?\s*:?-{2,}:?\s*(\|\s*:?-{2,}:?\s*)*\|?\s*$", RegexOptions.None, MatchTimeoutMilliseconds)]
    private static partial Regex DelimiterRow();

    [GeneratedRegex(@"^\s{0,3}([-*_])(\s*\1){2,}\s*$", RegexOptions.None, MatchTimeoutMilliseconds)]
    private static partial Regex ThematicBreak();

    [GeneratedRegex(@"^\s{0,3}\[[^\]]+\]:\s+\S+(\s+""[^""]*"")?\s*$", RegexOptions.None, MatchTimeoutMilliseconds)]
    private static partial Regex LinkDefinition();

    [GeneratedRegex(@"^\s{0,3}(>[ \t]?)+", RegexOptions.None, MatchTimeoutMilliseconds)]
    private static partial Regex Quote();

    [GeneratedRegex(@"^\s{0,3}#{1,6}(\s+|$)", RegexOptions.None, MatchTimeoutMilliseconds)]
    private static partial Regex Heading();

    [GeneratedRegex(@"\s+#+\s*$", RegexOptions.None, MatchTimeoutMilliseconds)]
    private static partial Regex ClosingHashes();

    // A plus before a figure is a sign of that figure, not a list mark.
    [GeneratedRegex(@"^(?<indent>\s*)(\*|\+(?!\s+\d))\s+", RegexOptions.None, MatchTimeoutMilliseconds)]
    private static partial Regex Bullet();

    [GeneratedRegex(@"(?<!`)(?<ticks>`+)(?!`) ?(?<code>.+?) ?(?<!`)\k<ticks>(?!`)", RegexOptions.None, MatchTimeoutMilliseconds)]
    private static partial Regex CodeSpan();

    [GeneratedRegex(@"!\[(?<text>[^\]]*)\]\((?:[^()\s]|\([^()\s]*\))*(?:\s+""[^""]*"")?\)", RegexOptions.None, MatchTimeoutMilliseconds)]
    private static partial Regex Image();

    [GeneratedRegex(@"\[(?<text>(?:[^\[\]]|\[[^\[\]]*\])*)\]\((?:[^()\s]|\([^()\s]*\))*(?:\s+""[^""]*"")?\)", RegexOptions.None, MatchTimeoutMilliseconds)]
    private static partial Regex Link();

    [GeneratedRegex(@"\[(?<text>[^\[\]]+)\]\[[^\[\]]*\]", RegexOptions.None, MatchTimeoutMilliseconds)]
    private static partial Regex ReferenceLink();

    [GeneratedRegex(@"!?\[\[(?!\s)(?:[^\[\]|]*\|)?(?<text>[^\[\]|]+)(?<!\s)\]\]", RegexOptions.None, MatchTimeoutMilliseconds)]
    private static partial Regex WikiLink();

    [GeneratedRegex(@"<(?<address>(?:https?://|mailto:)[^<>\s]+)>", RegexOptions.None, MatchTimeoutMilliseconds)]
    private static partial Regex AutoLink();

    [GeneratedRegex(@"<!--.*?(-->|$)", RegexOptions.None, MatchTimeoutMilliseconds)]
    private static partial Regex HtmlComment();

    // Only known tag names: "<server>" in a command line is a word the reader needs.
    [GeneratedRegex(@"</?(br|hr|p|div|li|ul|ol|tr|td|th|table|thead|tbody|h[1-6]|blockquote|details|summary)(\s[^<>]*)?/?>", RegexOptions.IgnoreCase, MatchTimeoutMilliseconds)]
    private static partial Regex BreakingTag();

    [GeneratedRegex(@"</?(a|b|i|u|s|em|strong|span|code|pre|sub|sup|kbd|mark|small|font|img|center|del|ins)(\s[^<>]*)?/?>", RegexOptions.IgnoreCase, MatchTimeoutMilliseconds)]
    private static partial Regex InlineTag();

    [GeneratedRegex(@"\*\*(?=[^\s*]|\*[^\s*])(?<text>.+?)(?<=\S)\*\*", RegexOptions.None, MatchTimeoutMilliseconds)]
    private static partial Regex StrongStars();

    [GeneratedRegex(@"(?<!\w)__(?=[^\s_]|_[^\s_])(?<text>.+?)(?<=\S)__(?!\w)", RegexOptions.None, MatchTimeoutMilliseconds)]
    private static partial Regex StrongUnderscores();

    [GeneratedRegex(@"~~(?=\S)(?<text>.+?)(?<=\S)~~", RegexOptions.None, MatchTimeoutMilliseconds)]
    private static partial Regex Struck();

    [GeneratedRegex(@"(?<![\w*\\/.])\*(?=[^\s*./\\])(?<text>[^*]+?)(?<=[^\s*\\/])\*(?![\w*])", RegexOptions.None, MatchTimeoutMilliseconds)]
    private static partial Regex EmphasisStar();

    [GeneratedRegex(@"(?<![\w\\])_(?=[^\s_])(?<text>.+?)(?<=[^\s_])_(?!\w)", RegexOptions.None, MatchTimeoutMilliseconds)]
    private static partial Regex EmphasisUnderscore();

    [GeneratedRegex(@"(?<!\\)\|", RegexOptions.None, MatchTimeoutMilliseconds)]
    private static partial Regex CellBorder();
}
