using Uaether.Core;
using Uaether.Transforms;

namespace Uaether.AddressSpace.Tests;

/// <summary>
/// セマンティック検証器のテスト（→ ADDRESSSPACE.md のエラーコード表）。
/// </summary>
public sealed class SemanticValidatorTests
{
    private static NodeEntry MakeNode(NodeId id, NodeClass nodeClass, NodeId? parent = null, string? dataType = null) =>
        new()
        {
            NodeId = id,
            BrowseName = new QualifiedName($"N{id.NumericId}", 1),
            NodeClass = nodeClass,
            ParentNodeId = parent,
            DataType = dataType,
        };

    private static string? CodeOf(IReadOnlyList<Diagnostic> diagnostics, string code) =>
        diagnostics.FirstOrDefault(d => d.Code == code)?.Code;

    [Fact]
    public void Validate_TransformOnNonVariable_ReportsError()
    {
        var model = new AddressSpaceModel();
        var node = MakeNode(new NodeId(5000), NodeClass.Object);
        node = new NodeEntry
        {
            NodeId = node.NodeId,
            BrowseName = node.BrowseName,
            NodeClass = NodeClass.Object,
            Transforms = [new TransformPipelineDeclaration(TransformDirection.Inbound, [new ScaleStageDeclaration(2)])],
        };
        model.AddNode(node);

        var diagnostics = new SemanticValidator().Validate(model);

        Assert.Equal("TRANSFORM_ON_NON_VARIABLE", CodeOf(diagnostics, "TRANSFORM_ON_NON_VARIABLE"));
    }

    [Fact]
    public void Validate_ReservedNodeId_ReportsError()
    {
        var model = new AddressSpaceModel();
        model.AddNode(MakeNode(new NodeId(1000, NodeIdRanges.PrimaryNamespaceIndex), NodeClass.Variable, dataType: "Double"));

        var diagnostics = new SemanticValidator().Validate(model);

        Assert.Equal("RESERVED_NODE_ID", CodeOf(diagnostics, "RESERVED_NODE_ID"));
    }

    [Fact]
    public void Validate_DuplicateBrowsePath_ReportsError()
    {
        var model = new AddressSpaceModel();
        var parent = new NodeId(5000);
        model.AddNode(MakeNode(parent, NodeClass.Object));
        model.AddNode(new NodeEntry
        {
            NodeId = new NodeId(5001),
            BrowseName = new QualifiedName("Dup", 1),
            NodeClass = NodeClass.Variable,
            ParentNodeId = parent,
            DataType = "Double",
        });
        model.AddNode(new NodeEntry
        {
            NodeId = new NodeId(5002),
            BrowseName = new QualifiedName("Dup", 1),
            NodeClass = NodeClass.Variable,
            ParentNodeId = parent,
            DataType = "Double",
        });

        var diagnostics = new SemanticValidator().Validate(model);

        Assert.Equal("DUPLICATE_BROWSE_PATH", CodeOf(diagnostics, "DUPLICATE_BROWSE_PATH"));
    }

    [Fact]
    public void Validate_PeriodicWithoutInterval_ReportsError()
    {
        var model = new AddressSpaceModel();
        var node = new NodeEntry
        {
            NodeId = new NodeId(5000),
            BrowseName = new QualifiedName("V", 1),
            NodeClass = NodeClass.Variable,
            DataType = "Double",
            Publishes = [new PublishDeclaration { Connector = "c1", Trigger = "Periodic" }],
        };
        model.AddNode(node);

        var diagnostics = new SemanticValidator().Validate(model);

        Assert.Equal("PUBLISH_INTERVAL_MISSING", CodeOf(diagnostics, "PUBLISH_INTERVAL_MISSING"));
    }

    [Fact]
    public void Validate_ConnectorNotFound_ReportsError()
    {
        var model = new AddressSpaceModel();
        var node = new NodeEntry
        {
            NodeId = new NodeId(5000),
            BrowseName = new QualifiedName("V", 1),
            NodeClass = NodeClass.Variable,
            DataType = "Double",
            Publishes = [new PublishDeclaration { Connector = "missing" }],
        };
        model.AddNode(node);

        var diagnostics = new SemanticValidator(knownConnectors: new HashSet<string>(StringComparer.Ordinal) { "known" })
            .Validate(model);

        Assert.Equal("CONNECTOR_NOT_FOUND", CodeOf(diagnostics, "CONNECTOR_NOT_FOUND"));
    }

    [Fact]
    public void Validate_CyclicStructure_ReportsError()
    {
        var model = new AddressSpaceModel();
        model.AddStructureType(new StructureTypeDeclaration { Name = "A", Fields = [new StructureFieldDeclaration("b", "B")] });
        model.AddStructureType(new StructureTypeDeclaration { Name = "B", Fields = [new StructureFieldDeclaration("a", "A")] });

        var diagnostics = new SemanticValidator().Validate(model);

        Assert.Equal("CYCLIC_STRUCTURE_TYPE", CodeOf(diagnostics, "CYCLIC_STRUCTURE_TYPE"));
    }

    [Fact]
    public void Validate_CastTypeMismatch_ReportsError()
    {
        var model = new AddressSpaceModel();
        var node = new NodeEntry
        {
            NodeId = new NodeId(5000),
            BrowseName = new QualifiedName("V", 1),
            NodeClass = NodeClass.Variable,
            DataType = "Double",
            Transforms = [new TransformPipelineDeclaration(TransformDirection.Inbound, [new CastStageDeclaration("String")])],
        };
        model.AddNode(node);

        var diagnostics = new SemanticValidator().Validate(model);

        Assert.Equal("TRANSFORM_TYPE_MISMATCH", CodeOf(diagnostics, "TRANSFORM_TYPE_MISMATCH"));
    }

    [Fact]
    public void Validate_TranslationInMap_ReportsWarning()
    {
        var model = new AddressSpaceModel();
        var node = new NodeEntry
        {
            NodeId = new NodeId(5000),
            BrowseName = new QualifiedName("V", 1),
            NodeClass = NodeClass.Variable,
            DataType = "String",
            Transforms = [new TransformPipelineDeclaration(TransformDirection.Inbound, [new MapStageDeclaration([new MapEntry("R", "稼働")])])],
        };
        model.AddNode(node);

        var diagnostics = new SemanticValidator().Validate(model);

        Assert.Equal(DiagnosticSeverity.Warning, diagnostics.First(d => d.Code == "TRANSLATION_IN_TRANSFORM").Severity);
    }

    [Fact]
    public void Validate_ArgumentsOnNonMethod_ReportsError()
    {
        var model = new AddressSpaceModel();
        model.AddNode(new NodeEntry
        {
            NodeId = new NodeId(5000),
            BrowseName = new QualifiedName("V", 1),
            NodeClass = NodeClass.Variable,
            DataType = "Double",
            Arguments = [new ArgumentDeclaration("In", "String", ArgumentDirection.Input)],
        });

        var diagnostics = new SemanticValidator().Validate(model);

        Assert.Equal("ARGUMENTS_ON_NON_METHOD", CodeOf(diagnostics, "ARGUMENTS_ON_NON_METHOD"));
    }

    [Fact]
    public void Validate_MethodWithoutObjectParent_ReportsError()
    {
        var model = new AddressSpaceModel();
        model.AddNode(MakeNode(new NodeId(5000), NodeClass.Variable, dataType: "Double"));
        model.AddNode(new NodeEntry
        {
            NodeId = new NodeId(5100),
            BrowseName = new QualifiedName("Start", 1),
            NodeClass = NodeClass.Method,
            ParentNodeId = new NodeId(5000),
        });

        var diagnostics = new SemanticValidator().Validate(model);

        Assert.Equal("METHOD_WITHOUT_OBJECT_PARENT", CodeOf(diagnostics, "METHOD_WITHOUT_OBJECT_PARENT"));
    }

    [Fact]
    public void Validate_MethodWithObjectParent_HasNoError()
    {
        var model = new AddressSpaceModel();
        model.AddNode(MakeNode(new NodeId(5000), NodeClass.Object));
        model.AddNode(new NodeEntry
        {
            NodeId = new NodeId(5100),
            BrowseName = new QualifiedName("Start", 1),
            NodeClass = NodeClass.Method,
            ParentNodeId = new NodeId(5000),
        });

        var diagnostics = new SemanticValidator().Validate(model);

        Assert.DoesNotContain(diagnostics, d => d.Severity == DiagnosticSeverity.Error);
    }

    [Fact]
    public void Validate_CleanModel_HasNoErrors()
    {
        var model = new AddressSpaceModel();
        model.AddNode(MakeNode(new NodeId(5000), NodeClass.Variable, dataType: "Double"));

        var diagnostics = new SemanticValidator().Validate(model);

        Assert.DoesNotContain(diagnostics, d => d.Severity == DiagnosticSeverity.Error);
    }
}
