namespace Uaether.Host;

/// <summary>
/// デフォルトのデモアドレス空間（→ DESIGN.md §11 仮想設備デモ）。
/// <c>Uaether:AddressSpacePath</c> 未指定時にこれをロードする。
/// </summary>
public static class DemoModel
{
    /// <summary>デモモデルの糖衣 XML。</summary>
    public const string Xml = """
    <?xml version="1.0" encoding="utf-8"?>
    <uaether:AddressSpace xmlns:uaether="urn:uaether:extensions" SchemaVersion="1.0" Source="demo">
      <uaether:Namespaces>
        <uaether:Namespace Index="1" Uri="urn:uaether:demo" />
      </uaether:Namespaces>
      <uaether:Nodes>
        <uaether:Node NodeId="ns=1;i=5000" BrowseName="1:Demo" DisplayName="Demo"
                      NodeClass="Object">
          <uaether:DeviceRef DeviceId="demo" />
        </uaether:Node>
        <uaether:Node NodeId="ns=1;i=5001" BrowseName="1:Temperature" DisplayName="温度"
                      NodeClass="Variable" ParentNodeId="ns=1;i=5000"
                      DataType="Double" AccessLevel="CurrentRead">
          <uaether:DriverMapping DeviceId="demo" Address="Temperature" DataType="Double" Unit="°C" />
          <uaether:EngineeringUnits Symbol="°C" NamespaceIndex="0" UnitId="20" />
        </uaether:Node>
        <uaether:Node NodeId="ns=1;i=5002" BrowseName="1:Pressure" DisplayName="圧力"
                      NodeClass="Variable" ParentNodeId="ns=1;i=5000"
                      DataType="Double" AccessLevel="CurrentRead">
          <uaether:DriverMapping DeviceId="demo" Address="Pressure" DataType="Double" Unit="MPa" />
        </uaether:Node>
        <uaether:Node NodeId="ns=1;i=5003" BrowseName="1:Counter" DisplayName="カウンタ"
                      NodeClass="Variable" ParentNodeId="ns=1;i=5000"
                      DataType="Int32" AccessLevel="CurrentRead">
          <uaether:DriverMapping DeviceId="demo" Address="Counter" DataType="Int32" />
        </uaether:Node>
        <uaether:Node NodeId="ns=1;i=5004" BrowseName="1:Setpoint" DisplayName="設定値"
                      NodeClass="Variable" ParentNodeId="ns=1;i=5000"
                      DataType="Double" AccessLevel="CurrentRead|CurrentWrite">
          <uaether:DriverMapping DeviceId="demo" Address="Setpoint" DataType="Double" />
          <uaether:Transform Direction="Outbound">
            <Clamp Low="0" High="100" OnViolation="Reject" />
          </uaether:Transform>
        </uaether:Node>
        <uaether:Node NodeId="ns=1;i=5005" BrowseName="1:RunState" DisplayName="稼働状態"
                      NodeClass="Variable" ParentNodeId="ns=1;i=5000"
                      DataType="String" AccessLevel="CurrentRead">
          <uaether:DriverMapping DeviceId="demo" Address="RunState" DataType="String" />
        </uaether:Node>
        <uaether:Node NodeId="ns=1;i=5100" BrowseName="1:Start" DisplayName="起動"
                      NodeClass="Method" ParentNodeId="ns=1;i=5000">
          <uaether:DriverMapping DeviceId="demo" WriteTarget="RunState" WriteValue="RUNNING" DataType="String" />
          <uaether:Operation />
        </uaether:Node>
        <uaether:Node NodeId="ns=1;i=5101" BrowseName="1:Stop" DisplayName="停止"
                      NodeClass="Method" ParentNodeId="ns=1;i=5000">
          <uaether:DriverMapping DeviceId="demo" WriteTarget="RunState" WriteValue="STOPPED" DataType="String" />
          <uaether:Operation />
        </uaether:Node>
      </uaether:Nodes>
    </uaether:AddressSpace>
    """;
}
