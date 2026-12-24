using System.Globalization;
using System.Xml.Linq;
using Uaether.AddressSpace;
using Uaether.Core;

namespace Uaether.Host;

/// <summary>
/// CSV タグリストを糖衣 XML へ変換する（→ DESIGN.md §4.4 / Issue #11）。
/// 1 行目をヘッダとし、正規列名 → CSV 列名を <c>column_mapping</c> で解決する。
/// </summary>
internal static class CsvTagListImporter
{
    private static readonly XNamespace Ns = SugarParser.ExtensionsNamespace;

    /// <summary>正規列名（未指定時は同名の CSV ヘッダを自動解決）。</summary>
    private static readonly string[] CanonicalColumns =
    [
        "name", "node_class", "data_type", "access_level",
        "device_id", "address", "register_type", "scale", "offset", "unit", "parent",
    ];

    /// <summary>
    /// 現糖衣 XML へ CSV のノードを追加・置換した結果を返す。
    /// </summary>
    /// <param name="currentXml">現在の糖衣 XML。</param>
    /// <param name="csv">CSV 内容（1 行目ヘッダ）。</param>
    /// <param name="columnMapping">正規列名 → CSV 列名。</param>
    /// <param name="nodeIdMap">NodeId 採番台帳（再インポートで再採番しない、→ §4.1.3）。</param>
    /// <param name="diagnostics">行レベルの警告・エラーを出力する。</param>
    /// <returns>更新後の糖衣 XML。</returns>
    /// <exception cref="FormatException">ヘッダ欠落など CSV 構造エラー。</exception>
    public static string BuildSugarXml(
        string currentXml,
        string csv,
        IReadOnlyDictionary<string, string> columnMapping,
        NodeIdMap nodeIdMap,
        List<Diagnostic> diagnostics)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(currentXml);
        ArgumentException.ThrowIfNullOrWhiteSpace(csv);
        ArgumentNullException.ThrowIfNull(nodeIdMap);
        ArgumentNullException.ThrowIfNull(diagnostics);

        var rows = ParseCsv(csv);
        if (rows.Count == 0)
        {
            throw new FormatException("CSV が空です。");
        }

        var header = rows[0];
        var columnIndex = ResolveColumns(header, columnMapping);
        if (columnIndex["name"] < 0)
        {
            throw new FormatException("CSV に name 列（または column_mapping による対応付け）が必要です。");
        }

        var doc = XDocument.Parse(currentXml);
        var nodes = doc.Root?.Element(Ns + "Nodes")
            ?? throw new FormatException("AddressSpace/Nodes 要素が見つかりません。");

        // 1 パス目: 行ごとの BrowseName / 親 BrowseName から NodeId を採番（親参照解決のため）
        var entries = new List<(int Row, string BrowseName, string? ParentName, IReadOnlyList<string> Fields)>();
        for (var i = 1; i < rows.Count; i++)
        {
            var fields = rows[i];
            var name = Field(fields, columnIndex["name"]);
            if (string.IsNullOrWhiteSpace(name))
            {
                diagnostics.Add(new Diagnostic(DiagnosticSeverity.Warning, "CSV_PARSE_ERROR",
                    $"{i + 1} 行目: name 列が空のためスキップしました。", null));
                continue;
            }

            entries.Add((i, name, Nullable(Field(fields, columnIndex["parent"])), fields));
        }

        // 親名 → NodeId を解決（同一バッチ内の親も、現モデルの BrowseName も引ける）。
        // BrowsePath は SugarNormalizer と同一規則「{ParentNodeId ?? "/"}|{BrowseName}」で採番する
        // （再インポートで再採番しない、→ §4.1.3）。親が後続行に現れるためトポロジカルに処理する。
        var idByBrowseName = new Dictionary<string, NodeId>(StringComparer.Ordinal);
        var parentIdByBrowseName = new Dictionary<string, NodeId?>(StringComparer.Ordinal);
        var pending = new List<(int Row, string BrowseName, string? ParentName, IReadOnlyList<string> Fields)>(entries);
        while (pending.Count > 0)
        {
            var progressed = false;
            for (var i = pending.Count - 1; i >= 0; i--)
            {
                var (row, browseName, parentName, _) = pending[i];
                if (parentName is not null && !idByBrowseName.ContainsKey(parentName) && FindByBrowseName(nodes, parentName) is null)
                {
                    continue; // 親が未解決（後続行）→ 次の周回で
                }

                var parentId = ResolveParentId(parentName, idByBrowseName, nodes, row, diagnostics);
                var browsePath = $"{parentId?.ToString() ?? "/"}|1:{browseName}";
                idByBrowseName[browseName] = nodeIdMap.Allocate(browsePath, null);
                parentIdByBrowseName[browseName] = parentId;
                pending.RemoveAt(i);
                progressed = true;
            }

            if (!progressed)
            {
                // 循環参照など親が解けない残りはトップレベルとして扱う
                foreach (var (row, browseName, parentName, _) in pending)
                {
                    diagnostics.Add(new Diagnostic(DiagnosticSeverity.Warning, "CSV_PARSE_ERROR",
                        $"{row + 1} 行目: 親 '{parentName}' を解決できません。トップレベルに配置しました。", null));
                    idByBrowseName[browseName] = nodeIdMap.Allocate($"/|1:{browseName}", null);
                    parentIdByBrowseName[browseName] = null;
                }

                pending.Clear();
            }
        }

        // 2 パス目: ノード要素を構築して差し込み
        foreach (var (row, browseName, _, fields) in entries)
        {
            var nodeId = idByBrowseName[browseName];
            var parentId = parentIdByBrowseName[browseName];
            var element = BuildNodeElement(nodeId, parentId, browseName, fields, columnIndex, row, diagnostics);
            var existingElement = FindByNodeId(nodes, nodeId.ToString());
            if (existingElement is not null)
            {
                existingElement.ReplaceWith(element);
            }
            else
            {
                nodes.Add(element);
            }
        }

        return doc.ToString();
    }

    private static NodeId? ResolveParentId(
        string? parentName,
        Dictionary<string, NodeId> idByBrowseName,
        XElement nodes,
        int row,
        List<Diagnostic> diagnostics)
    {
        if (parentName is null)
        {
            return null;
        }

        if (idByBrowseName.TryGetValue(parentName, out var batchParentId))
        {
            return batchParentId;
        }

        var existing = FindByBrowseName(nodes, parentName);
        if (existing is null)
        {
            diagnostics.Add(new Diagnostic(DiagnosticSeverity.Warning, "CSV_PARSE_ERROR",
                $"{row + 1} 行目: 親 '{parentName}' が見つかりません。トップレベルに配置しました。", null));
            return null;
        }

        return NodeId.TryParse(existing.Attribute("NodeId")?.Value ?? string.Empty, out var existingId)
            ? existingId
            : null;
    }

    private static XElement BuildNodeElement(
        NodeId nodeId,
        NodeId? parentId,
        string browseName,
        IReadOnlyList<string> fields,
        Dictionary<string, int> columnIndex,
        int row,
        List<Diagnostic> diagnostics)
    {
        var nodeClass = Nullable(Field(fields, columnIndex["node_class"])) ?? "Variable";
        var dataType = Nullable(Field(fields, columnIndex["data_type"]));
        var accessLevel = Nullable(Field(fields, columnIndex["access_level"]));
        var deviceId = Nullable(Field(fields, columnIndex["device_id"]));
        var address = Nullable(Field(fields, columnIndex["address"]));
        var registerType = Nullable(Field(fields, columnIndex["register_type"]));
        var scale = Nullable(Field(fields, columnIndex["scale"]));
        var offset = Nullable(Field(fields, columnIndex["offset"]));
        var unit = Nullable(Field(fields, columnIndex["unit"]));

        if (nodeClass.Equals("Variable", StringComparison.OrdinalIgnoreCase) && dataType is null)
        {
            diagnostics.Add(new Diagnostic(DiagnosticSeverity.Warning, "CSV_PARSE_ERROR",
                $"{row + 1} 行目: data_type 未指定のため Double を仮定しました。", null));
            dataType = "Double";
        }

        var element = new XElement(Ns + "Node",
            new XAttribute("NodeId", nodeId.ToString()),
            new XAttribute("BrowseName", $"1:{browseName}"),
            new XAttribute("DisplayName", browseName),
            new XAttribute("NodeClass", nodeClass));

        if (parentId is not null)
        {
            element.Add(new XAttribute("ParentNodeId", parentId.Value.ToString()));
        }

        if (dataType is not null)
        {
            element.Add(new XAttribute("DataType", dataType));
        }

        if (accessLevel is not null)
        {
            element.Add(new XAttribute("AccessLevel", accessLevel));
        }

        if (deviceId is not null || address is not null)
        {
            var mapping = new XElement(Ns + "DriverMapping", new XAttribute("DeviceId", deviceId ?? string.Empty));
            if (address is not null)
            {
                mapping.Add(new XAttribute("Address", address));
            }

            if (registerType is not null)
            {
                mapping.Add(new XAttribute("RegisterType", registerType));
            }

            if (dataType is not null)
            {
                mapping.Add(new XAttribute("DataType", dataType));
            }

            if (scale is not null)
            {
                mapping.Add(new XAttribute("Scale", ParseDouble(scale, "scale", row, diagnostics)));
            }

            if (offset is not null)
            {
                mapping.Add(new XAttribute("Offset", ParseDouble(offset, "offset", row, diagnostics)));
            }

            if (unit is not null)
            {
                mapping.Add(new XAttribute("Unit", unit));
            }

            element.Add(mapping);
        }

        return element;
    }

    private static double ParseDouble(string value, string column, int row, List<Diagnostic> diagnostics)
    {
        if (double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed))
        {
            return parsed;
        }

        diagnostics.Add(new Diagnostic(DiagnosticSeverity.Warning, "CSV_PARSE_ERROR",
            $"{row + 1} 行目: {column} の値 '{value}' を数値として解釈できません。既定値を使用しました。", null));
        return column == "scale" ? 1.0 : 0.0;
    }

    private static Dictionary<string, int> ResolveColumns(List<string> header, IReadOnlyDictionary<string, string> mapping)
    {
        var normalized = header.Select(h => h.Trim().ToLowerInvariant()).ToList();
        var result = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var canonical in CanonicalColumns)
        {
            var csvName = mapping.TryGetValue(canonical, out var mapped) ? mapped : canonical;
            result[canonical] = normalized.IndexOf(csvName.Trim().ToLowerInvariant());
        }

        return result;
    }

    private static string Field(IReadOnlyList<string> fields, int index) =>
        index >= 0 && index < fields.Count ? fields[index] : string.Empty;

    private static string? Nullable(string value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static XElement? FindByNodeId(XElement nodes, string nodeId) =>
        nodes.Elements(Ns + "Node").FirstOrDefault(e => e.Attribute("NodeId")?.Value == nodeId);

    private static XElement? FindByBrowseName(XElement nodes, string browseName) =>
        nodes.Elements(Ns + "Node").FirstOrDefault(e =>
        {
            var bn = e.Attribute("BrowseName")?.Value;
            return bn is not null && (bn == browseName || bn.EndsWith($":{browseName}", StringComparison.Ordinal));
        });

    /// <summary>RFC 4180 準拠の CSV パーサ（引用符・エスケープ・CRLF 対応）。</summary>
    private static List<List<string>> ParseCsv(string csv)
    {
        var rows = new List<List<string>>();
        var current = new List<string>();
        var field = new System.Text.StringBuilder();
        var inQuotes = false;
        for (var i = 0; i < csv.Length; i++)
        {
            var c = csv[i];
            if (inQuotes)
            {
                if (c == '"')
                {
                    if (i + 1 < csv.Length && csv[i + 1] == '"')
                    {
                        field.Append('"');
                        i++;
                    }
                    else
                    {
                        inQuotes = false;
                    }
                }
                else
                {
                    field.Append(c);
                }
            }
            else
            {
                switch (c)
                {
                    case '"':
                        inQuotes = true;
                        break;
                    case ',':
                        current.Add(field.ToString());
                        field.Clear();
                        break;
                    case '\r':
                        break;
                    case '\n':
                        current.Add(field.ToString());
                        field.Clear();
                        rows.Add(current);
                        current = [];
                        break;
                    default:
                        field.Append(c);
                        break;
                }
            }
        }

        if (field.Length > 0 || current.Count > 0)
        {
            current.Add(field.ToString());
            rows.Add(current);
        }

        return rows;
    }
}
