namespace UaetherGodot;

using Godot;

/// <summary>
/// PoC エントリ（§5.5.4 ゲートの最小形）: シーンツリーが headless で起動・解決できることの確認。
/// 本来は ISceneHost 実装（§5.5.2）と gRPC ストリーム購読がここに載る。
/// </summary>
public partial class Main : Node
{
    public override void _Ready()
    {
        GD.Print("[UaetherGodot] headless OK — scene tree resolved");
        GetTree().Quit();
    }
}
