using System.Xml;
using System.Xml.Linq;
using Uaether.AddressSpace;

namespace Uaether.Host.Web;

/// <summary>
/// 適用前プレビュー用の差分計算（→ Issue #63 / UIUX.md §7 A4）。
/// 現リビジョンの糖衣 XML とドラフト XML の line-based unified diff と、
/// ノード単位の影響範囲（追加 / 修正 / 削除）・変換段数のサマリを返す。
/// </summary>
public static class SugarDiff
{
    private const int ContextLines = 3;

    /// <summary>差分結果。</summary>
    /// <param name="UnifiedDiff">unified diff 本文（変更なしなら空文字）。</param>
    /// <param name="AddedNodes">追加ノード数。</param>
    /// <param name="ModifiedNodes">変更ノード数。</param>
    /// <param name="RemovedNodes">削除ノード数。</param>
    /// <param name="StagesBefore">現 XML の変換段数。</param>
    /// <param name="StagesAfter">ドラフトの変換段数。</param>
    /// <param name="Diagnostics">ドラフト解析の診断（解析失敗時のみ PARSE_ERROR）。</param>
    public sealed record Preview(
        string UnifiedDiff,
        int AddedNodes,
        int ModifiedNodes,
        int RemovedNodes,
        int StagesBefore,
        int StagesAfter,
        IReadOnlyList<Diagnostic> Diagnostics)
    {
        /// <summary>影響ノード数の合計（未保存バッジの N に使う）。</summary>
        public int AffectedNodes => AddedNodes + ModifiedNodes + RemovedNodes;
    }

    /// <summary>現 XML とドラフトの差分を計算する。</summary>
    /// <param name="currentXml">現リビジョンの糖衣 XML。</param>
    /// <param name="draftXml">ドラフト（適用予定）の糖衣 XML。</param>
    /// <returns>unified diff とノード / 変換段数サマリ。</returns>
    public static Preview Compute(string currentXml, string draftXml)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(currentXml);
        ArgumentException.ThrowIfNullOrWhiteSpace(draftXml);

        var diff = BuildUnifiedDiff(SplitLines(currentXml), SplitLines(draftXml));

        if (!TryRead(draftXml, out var draftNodes, out var draftStages, out var parseError))
        {
            // ドラフトが壊れていても diff 自体は表示できる（ノード集計は 0、診断を付ける）
            return new Preview(diff, 0, 0, 0, CountStages(currentXml), 0,
                parseError is null ? [] : [new Diagnostic(DiagnosticSeverity.Error, "PARSE_ERROR", parseError, null)]);
        }

        TryRead(currentXml, out var currentNodes, out var currentStages, out _);

        var added = draftNodes.Keys.Except(currentNodes.Keys).Count();
        var removed = currentNodes.Keys.Except(draftNodes.Keys).Count();
        var modified = currentNodes.Keys
            .Intersect(draftNodes.Keys)
            .Count(key => !string.Equals(currentNodes[key], draftNodes[key], StringComparison.Ordinal));

        return new Preview(diff, added, modified, removed, currentStages, draftStages, []);
    }

    private static string[] SplitLines(string xml) =>
        xml.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');

    /// <summary>ノード宣言（キー → 正規化 XML）と変換段数を数える。解析失敗時は false。</summary>
    private static bool TryRead(
        string xml,
        out Dictionary<string, string> nodes,
        out int stages,
        out string? parseError)
    {
        nodes = [];
        stages = 0;
        parseError = null;
        try
        {
            var doc = XDocument.Parse(xml);

            foreach (var element in doc.Descendants().Where(e => IsNodeElement(e.Name)))
            {
                var key = element.Attribute("NodeId")?.Value
                    ?? element.Attribute("BrowseName")?.Value
                    ?? element.Name.LocalName;
                nodes[key] = Normalize(element);
            }

            stages = doc.Descendants().Count(e => e.Name.LocalName == "Transform");
            return true;
        }
        catch (XmlException ex)
        {
            parseError = ex.Message;
            return false;
        }
    }

    private static bool IsNodeElement(XName name) =>
        name.LocalName is "Node" or "VariableNode" or "ObjectNode" or "MethodNode";

    /// <summary>属性・子の構造を安定した文字列に正規化する（整形差だけの変更を誤検出しないため）。</summary>
    private static string Normalize(XElement element)
    {
        var builder = new System.Text.StringBuilder();
        foreach (var attribute in element.Attributes().OrderBy(a => a.Name.ToString(), StringComparer.Ordinal))
        {
            builder.Append(attribute.Name).Append('=').Append(attribute.Value).Append(';');
        }

        foreach (var child in element.Elements().OrderBy(c => c.Name.ToString(), StringComparer.Ordinal))
        {
            builder.Append('\n').Append(Normalize(child));
        }

        return builder.ToString();
    }

    private static int CountStages(string xml)
    {
        try
        {
            return XDocument.Parse(xml).Descendants().Count(e => e.Name.LocalName == "Transform");
        }
        catch (XmlException)
        {
            return 0;
        }
    }

    /// <summary>行単位の編集スクリプト。</summary>
    private enum Op
    {
        /// <summary>据え置き。</summary>
        Keep,

        /// <summary>削除。</summary>
        Delete,

        /// <summary>追加。</summary>
        Insert,
    }

    /// <summary>LCS による line-based unified diff（コンテキスト <see cref="ContextLines"/> 行、git 形式）。テスト可能にするため public。</summary>
    public static string BuildUnifiedDiff(string[] oldLines, string[] newLines)
    {
        // 共通の先頭 / 末尾を落として LCS 表を縮める（設定ファイルサイズ対策）
        var prefix = 0;
        while (prefix < oldLines.Length && prefix < newLines.Length && oldLines[prefix] == newLines[prefix])
        {
            prefix++;
        }

        var suffix = 0;
        while (suffix < oldLines.Length - prefix && suffix < newLines.Length - prefix &&
               oldLines[^(1 + suffix)] == newLines[^(1 + suffix)])
        {
            suffix++;
        }

        // hunk のコンテキスト行を削り過ぎないよう、共通幅から ContextLines 分だけ手前までしか落さない
        var trimStart = Math.Max(0, prefix - ContextLines);
        var trimEnd = Math.Max(0, suffix - ContextLines);
        var a = oldLines[trimStart..(oldLines.Length - trimEnd)];
        var b = newLines[trimStart..(newLines.Length - trimEnd)];
        if (a.Length == 0 && b.Length == 0)
        {
            return string.Empty;
        }

        // 編集スクリプトを LCS DP で構築
        var lcs = new int[a.Length + 1, b.Length + 1];
        for (var i = a.Length - 1; i >= 0; i--)
        {
            for (var j = b.Length - 1; j >= 0; j--)
            {
                lcs[i, j] = a[i] == b[j] ? lcs[i + 1, j + 1] + 1 : Math.Max(lcs[i + 1, j], lcs[i, j + 1]);
            }
        }

        var script = new List<(Op Op, string Line)>();
        var ai = 0;
        var bj = 0;
        while (ai < a.Length && bj < b.Length)
        {
            if (a[ai] == b[bj])
            {
                script.Add((Op.Keep, a[ai]));
                ai++;
                bj++;
            }
            else if (lcs[ai + 1, bj] >= lcs[ai, bj + 1])
            {
                script.Add((Op.Delete, a[ai]));
                ai++;
            }
            else
            {
                script.Add((Op.Insert, b[bj]));
                bj++;
            }
        }

        while (ai < a.Length)
        {
            script.Add((Op.Delete, a[ai++]));
        }

        while (bj < b.Length)
        {
            script.Add((Op.Insert, b[bj++]));
        }

        return RenderHunks(script, trimStart);
    }

    /// <summary>編集スクリプトから @@ ヘッダ付き hunks を描画する。</summary>
    private static string RenderHunks(List<(Op Op, string Line)> script, int offset)
    {
        var changed = Enumerable.Range(0, script.Count).Where(k => script[k].Op != Op.Keep).ToArray();
        if (changed.Length == 0)
        {
            return string.Empty;
        }

        // 変更点の間隔がコンテキスト幅より近ければ同じ hunk にマージし、範囲 [start, end] を決める
        var ranges = new List<(int Start, int End)>();
        var start = Math.Max(0, changed[0] - ContextLines);
        var end = changed[0];
        for (var k = 1; k < changed.Length; k++)
        {
            if (changed[k] - end <= ContextLines * 2)
            {
                end = changed[k];
            }
            else
            {
                ranges.Add((start, Math.Min(end + ContextLines, script.Count - 1)));
                start = Math.Max(0, changed[k] - ContextLines);
                end = changed[k];
            }
        }

        ranges.Add((start, Math.Min(end + ContextLines, script.Count - 1)));

        var outLines = new List<string>();
        foreach (var (rangeStart, rangeEnd) in ranges)
        {
            var hunk = script.GetRange(rangeStart, rangeEnd - rangeStart + 1);
            var oldCount = hunk.Count(e => e.Op != Op.Insert);
            var newCount = hunk.Count(e => e.Op != Op.Delete);

            // hunk 開始位置までの据え置き / 削除 / 追加を数えて旧 / 新側の開始行を確定
            var oldBefore = 0;
            var newBefore = 0;
            for (var k = 0; k < rangeStart; k++)
            {
                if (script[k].Op != Op.Insert)
                {
                    oldBefore++;
                }

                if (script[k].Op != Op.Delete)
                {
                    newBefore++;
                }
            }

            outLines.Add($"@@ -{offset + oldBefore + 1},{oldCount} +{offset + newBefore + 1},{newCount} @@");
            foreach (var (op, line) in hunk)
            {
                outLines.Add((op switch
                {
                    Op.Delete => '-',
                    Op.Insert => '+',
                    _ => ' ',
                }) + line);
            }
        }

        return string.Join("\n", outLines);
    }
}
