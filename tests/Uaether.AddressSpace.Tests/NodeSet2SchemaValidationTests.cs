using System.Xml;
using System.Xml.Linq;
using System.Xml.Schema;
using Uaether.Core;

namespace Uaether.AddressSpace.Tests;

/// <summary>
/// NodeSet2 エクスポート出力を OPC Foundation 公式 XSD で検証する（→ DESIGN.md §4.1 / Issue #13）。
/// <para>
/// 公式 XSD は <c>schemas/official/UANodeSet.xsd</c>（OPC Federation AISBL、MIT、SPDX ヘッダー付き）
/// を同梱する。uaether は NodeSet2 の既定名前空間として
/// <c>http://opcfoundation.org/UA/2008/02/Types.xsd</c> を使うため（→ §17 参考）、
/// 検証時は公式名前空間 <c>http://opcfoundation.org/UA/2011/03/UANodeSet.xsd</c> へ写像してから
/// 構造検証する。uaether 固有の <c>ux:</c> ルート属性（SchemaVersion / Source）は
/// 公式スキーマに存在しないため除去して検証する（→ §4.1.1「メタデータはノードで表す」）。
/// </para>
/// </summary>
public sealed class NodeSet2SchemaValidationTests
{
    private const string OfficialNamespace = "http://opcfoundation.org/UA/2011/03/UANodeSet.xsd";

    private static string RepoRoot =>
        Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));

    private static string XsdPath =>
        Path.Combine(RepoRoot, "schemas", "official", "UANodeSet.xsd");

    private static string SamplePath =>
        Path.Combine(RepoRoot, "schemas", "samples", "factory-basic.xml");

    private static string SugarXsdPath =>
        Path.Combine(RepoRoot, "schemas", "uaether-sugar.xsd");

    private static AddressSpaceModel LoadSugar()
    {
        var doc = new SugarParser().Parse(File.ReadAllText(SamplePath), SugarXsdPath);
        return SugarNormalizer.Normalize(doc, new NodeIdMap { EnforceReservedRanges = false });
    }

    /// <summary>
    /// エクスポート出力を公式名前空間へ写像し、ux: 固有属性を除去したドキュメントを作る。
    /// </summary>
    private static XDocument ToOfficialNamespace(string exportedXml)
    {
        var doc = XDocument.Parse(exportedXml);
        var official = XNamespace.Get(OfficialNamespace);
        var ux = XNamespace.Get(NodeSet2Constants.ConfigNamespace);
        var oldTypes = XNamespace.Get(NodeSet2Constants.TypesNamespace);

        // 旧既定名前空間の xmlns 宣言を除去（公式 ns へ写像後、再宣言させる）
        foreach (var attribute in doc.Descendants().Attributes()
                     .Where(a => a.IsNamespaceDeclaration && a.Value == oldTypes.NamespaceName)
                     .ToList())
        {
            attribute.Remove();
        }

        foreach (var element in doc.Descendants())
        {
            element.Name = official + element.Name.LocalName;
            foreach (var attribute in element.Attributes().Where(a => a.Name.Namespace == ux).ToList())
            {
                attribute.Remove();
            }
        }

        return doc;
    }

    private static void Validate(XDocument document)
    {
        Assert.True(File.Exists(XsdPath), $"公式 XSD が見つかりません: {XsdPath}");

        var schemas = new XmlSchemaSet();
        using (var xsdReader = XmlReader.Create(XsdPath))
        {
            schemas.Add(null, xsdReader);
        }
        schemas.Compile();

        var settings = new XmlReaderSettings
        {
            ValidationType = ValidationType.Schema,
            Schemas = schemas,
        };

        var errors = new List<string>();
        settings.ValidationEventHandler += (_, e) => errors.Add(e.Message);

        using var reader = XmlReader.Create(new StringReader(document.ToString()), settings);
        while (reader.Read())
        {
            // 全ノードを走査して検証エラーを収集する
        }

        if (errors.Count > 0)
        {
            File.WriteAllText(
                Path.Combine(Path.GetTempPath(), "uaether-xsd-errors.txt"),
                string.Join(Environment.NewLine, errors));
        }

        Assert.Empty(errors);
    }

    [Fact]
    [Trait("Category", "Schema")]
    public void Export_DemoModel_ValidatesAgainstOfficialXsd()
    {
        var exported = new NodeSet2Exporter().Export(LoadSugar());

        Validate(ToOfficialNamespace(exported));
    }

    [Fact]
    [Trait("Category", "Schema")]
    public void Export_TypeNodes_ValidatesAgainstOfficialXsd()
    {
        // ObjectType / VariableType / ReferenceType を含むモデル（→ Issue #1 の型ノード）
        var xml = """
            <uaether:AddressSpace xmlns:uaether="urn:uaether:extensions" SchemaVersion="1.0">
              <uaether:Nodes>
                <uaether:Node NodeId="ns=1;i=5000" BrowseName="1:Line" NodeClass="ObjectType" IsAbstract="false" />
                <uaether:Node NodeId="ns=1;i=5001" BrowseName="1:Temp" NodeClass="VariableType"
                              DataType="Double" />
                <uaether:Node NodeId="ns=1;i=5002" BrowseName="1:HasComponent2" NodeClass="ReferenceType" />
              </uaether:Nodes>
            </uaether:AddressSpace>
            """;
        var model = SugarNormalizer.Normalize(new SugarParser().Parse(xml), new NodeIdMap());

        var exported = new NodeSet2Exporter().Export(model);

        Validate(ToOfficialNamespace(exported));
    }

    [Fact]
    [Trait("Category", "Schema")]
    public void OfficialXsd_IsSelfContainedAndLoadable()
    {
        // 公式 XSD が import なしで単体ロードできること（CI で取得スクリプト不要を保証）
        using var xsdReader = XmlReader.Create(XsdPath);
        var schema = XmlSchema.Read(xsdReader, (_, _) => { });

        Assert.NotNull(schema);
        Assert.Equal(OfficialNamespace, schema!.TargetNamespace);
    }
}
