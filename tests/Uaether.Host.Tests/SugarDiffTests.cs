using Uaether.AddressSpace;
using Uaether.Host.Web;

namespace Uaether.Host.Tests;

/// <summary>
/// 適用前プレビューの差分計算 <see cref="SugarDiff"/> のテスト（→ Issue #63 / UIUX.md §7 A4）。
/// </summary>
public sealed class SugarDiffTests
{
    private const string Current = """
        <uaether:AddressSpace xmlns:uaether="urn:uaether:extensions" SchemaVersion="1.0">
          <uaether:Nodes>
            <uaether:Node NodeId="ns=1;i=5001" BrowseName="1:Temp" NodeClass="Variable">
              <uaether:DriverMapping DeviceId="plc" Address="40001" />
            </uaether:Node>
            <uaether:Node NodeId="ns=1;i=5002" BrowseName="1:Flow" NodeClass="Variable">
              <uaether:DriverMapping DeviceId="plc" Address="40002" />
            </uaether:Node>
          </uaether:Nodes>
        </uaether:AddressSpace>
        """;

    [Fact]
    public void Compute_NoChange_ReturnsEmptyDiffAndZeroSummary()
    {
        var preview = SugarDiff.Compute(Current, Current);

        Assert.Equal(string.Empty, preview.UnifiedDiff);
        Assert.Equal(0, preview.AffectedNodes);
        Assert.Empty(preview.Diagnostics);
    }

    [Fact]
    public void Compute_ModifiedMapping_CountsModifiedAndProducesHunk()
    {
        var draft = Current.Replace("40002", "40009", StringComparison.Ordinal);

        var preview = SugarDiff.Compute(Current, draft);

        Assert.Equal(1, preview.ModifiedNodes);
        Assert.Equal(0, preview.AddedNodes);
        Assert.Equal(0, preview.RemovedNodes);
        Assert.Contains("+", preview.UnifiedDiff, StringComparison.Ordinal);
        Assert.Contains("-", preview.UnifiedDiff, StringComparison.Ordinal);
        Assert.StartsWith("@@ -", preview.UnifiedDiff, StringComparison.Ordinal);
    }

    [Fact]
    public void Compute_AddedNodeWithTransform_CountsNodeAndStageDelta()
    {
        var draft = Current.Replace(
            "  </uaether:Nodes>",
            """
                <uaether:Node NodeId="ns=1;i=5003" BrowseName="1:Set" NodeClass="Variable">
                  <uaether:Transform Direction="Outbound">
                    <Clamp Low="0" High="100" />
                  </uaether:Transform>
                </uaether:Node>
              </uaether:Nodes>
            """,
            StringComparison.Ordinal);

        var preview = SugarDiff.Compute(Current, draft);

        Assert.Equal(1, preview.AddedNodes);
        Assert.Equal(0, preview.ModifiedNodes);
        Assert.Equal(1, preview.StagesAfter);
        Assert.Equal(0, preview.StagesBefore);
    }

    [Fact]
    public void Compute_RemovedNode_CountsRemoved()
    {
        var lines = Current.Split('\n').ToList();
        var start = lines.FindIndex(l => l.Contains("5002", StringComparison.Ordinal));
        Assert.True(start >= 0);
        lines.RemoveRange(start, 3); // 開始 / DriverMapping / 閉じ の 3 行
        var draft = string.Join("\n", lines);

        var preview = SugarDiff.Compute(Current, draft);

        Assert.Equal(1, preview.RemovedNodes);
        Assert.Equal(0, preview.ModifiedNodes);
    }

    [Fact]
    public void Compute_WhitespaceOnlyReformat_IsNotModified()
    {
        // 属性順・インデントだけ違う同一ノード → 正規化により「変更なし」
        var draft = Current.Replace(
            """<uaether:Node NodeId="ns=1;i=5001" BrowseName="1:Temp" NodeClass="Variable">""",
            """<uaether:Node BrowseName="1:Temp" NodeClass="Variable"   NodeId="ns=1;i=5001">""",
            StringComparison.Ordinal);

        var preview = SugarDiff.Compute(Current, draft);

        // 行テキストは変わるため diff 自体は出るが、ノード集計は 0
        Assert.Equal(0, preview.ModifiedNodes);
    }

    [Fact]
    public void Compute_BrokenDraft_ReportsParseErrorButStillDiffs()
    {
        var draft = Current + "<uaether:Node";

        var preview = SugarDiff.Compute(Current, draft);

        Assert.Contains(preview.Diagnostics, d => d.Code == "PARSE_ERROR" && d.Severity == DiagnosticSeverity.Error);
        Assert.Contains("+", preview.UnifiedDiff, StringComparison.Ordinal);
    }

    [Fact]
    public void BuildUnifiedDiff_PrefixSuffixTrim_UsesOriginalLineNumbers()
    {
        var oldLines = Enumerable.Range(1, 20).Select(i => $"line{i}").ToArray();
        var newLines = oldLines.ToArray();
        newLines[9] = "line10-changed";

        var diff = SugarDiff.BuildUnifiedDiff(oldLines, newLines);

        // 変更は 10 行目（インデックス 9）→ コンテキスト 3 行前で @@ ヘッダの開始は 7
        Assert.StartsWith("@@ -7,7 +7,7 @@", diff, StringComparison.Ordinal);
        Assert.Contains("-line10", diff, StringComparison.Ordinal);
        Assert.Contains("+line10-changed", diff, StringComparison.Ordinal);
    }
}
