namespace UaetherGodot;

using System.Threading.Tasks;
using Godot;

/// <summary>
/// PoC エントリ（§5.5.4 ゲートの最小形）: 静的オブジェクト（立方体）を描画し、
/// プレゼン完了を待って PNG スナップショットする。
/// 本来は ISceneHost 実装（§5.5.2）と gRPC ストリーム購読がここに載る。
/// </summary>
public partial class Main : Node
{
    public override void _Ready()
    {
        GD.Print("[UaetherGodot] OK — scene tree resolved");

        // 背景色のある WorldEnvironment（暗い環境だと黒背景に沈む）
        var env = new Godot.Environment();
        env.BackgroundMode = Environment.BGMode.Color;
        env.BackgroundColor = new Color(0.55f, 0.65f, 0.8f);
        var we = new WorldEnvironment { Environment = env };
        AddChild(we);

        // 静的オブジェクト（緑の立方体）
        var mesh = new MeshInstance3D
        {
            Mesh = new BoxMesh(),
            MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(0.2f, 0.7f, 0.35f) },
        };
        AddChild(mesh);

        var light = new DirectionalLight3D { Position = new Vector3(3, 5, 2), ShadowEnabled = true };
        AddChild(light);
        light.LookAt(Vector3.Zero);

        var cam = new Camera3D { Position = new Vector3(2.5f, 1.8f, 3.2f) };
        AddChild(cam);
        cam.LookAt(Vector3.Zero);

        _ = CaptureAfterFrames();
    }

    private async Task CaptureAfterFrames()
    {
        // 描画が確実に出るまで少し待つ（swapchain プレゼン後）
        await ToSignal(GetTree().CreateTimer(0.8), SceneTreeTimer.SignalName.Timeout);
        var img = GetViewport().GetTexture()?.GetImage();
        if (img != null)
        {
            var path = ProjectSettings.GlobalizePath("res://poc-snapshot.png");
            img.SavePng(path);
            // 1 サンプルの輝度で黒画像でないことを機械確認
            var px = img.GetPixel(img.GetWidth() / 2, img.GetHeight() / 4);
            GD.Print($"[UaetherGodot] snapshot saved: {path} ({img.GetWidth()}x{img.GetHeight()}) sample=R{px.R:F2},G{px.G:F2},B{px.B:F2}");
        }
        else
        {
            GD.Print("[UaetherGodot] headless — no render texture");
        }
        GetTree().Quit();
    }
}
