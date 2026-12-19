using System.Xml;
using System.Xml.Schema;

namespace Uaether.AddressSpace.Tests;

/// <summary>
/// schemas/uaether-sugar.xsd とサンプルの整合を検証する（→ CI の schema ジョブ）。
/// これは糖衣記法のスキーマであり、アドレス空間の内部表現は NodeSet2（→ §4.1）。
/// </summary>
public sealed class AddressSpaceSchemaTests
{
    private static string RepoRoot =>
        Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));

    private static string XsdPath =>
        Path.Combine(RepoRoot, "schemas", "uaether-sugar.xsd");

    [Fact]
    [Trait("Category", "Schema")]
    public void Xsd_IsWellFormed()
    {
        // DTD 無効・XmlResolver なし（CA5371）
        var readerSettings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
        };
        using var reader = XmlReader.Create(XsdPath, readerSettings);
        var schema = XmlSchema.Read(reader, (_, _) => { });
        Assert.NotNull(schema);
        Assert.Equal("urn:uaether:extensions", schema!.TargetNamespace);
    }

    [Fact]
    [Trait("Category", "Schema")]
    public void SampleFactoryBasic_ValidatesAgainstXsd()
    {
        var sample = Path.Combine(RepoRoot, "schemas", "samples", "factory-basic.xml");
        Assert.True(File.Exists(sample));

        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            ValidationType = ValidationType.Schema,
        };
        settings.Schemas.Add(null, XsdPath);
        var errors = new List<string>();
        settings.ValidationEventHandler += (_, e) => errors.Add(e.Message);

        using var reader = XmlReader.Create(sample, settings);
        while (reader.Read()) { }

        Assert.True(errors.Count == 0, string.Join(Environment.NewLine, errors));
    }
}
