namespace UaetherGodot;

using System.Threading.Tasks;
using Godot;

/// <summary>
/// PoC エントリ（§5.5.4 ゲートの最小形・静的シーン）:
/// プリミティブで構成したプラント設備（モータ→ポンプ→タンク＋配管＋床）を実 GPU で描画し、
/// プレゼン完了後に PNG スナップショットする。glTF 実機モデル読み込みは本ゲートの次段階。
/// 本来は ISceneHost 実装（§5.5.2）と gRPC ストリーム購読がここに載る。
/// </summary>
public partial class Main : Node
{
    public override void _Ready()
    {
        GD.Print("[UaetherGodot] OK — scene tree resolved");
        BuildEnvironment();
        BuildPlant();

        var cam = new Camera3D { Position = new Vector3(6.5f, 4.2f, 7.5f), Current = true };
        AddChild(cam);
        cam.LookAt(new Vector3(0.4f, 0.9f, 0f));

        _ = CaptureLater();
    }

    private void BuildEnvironment()
    {
        var skyMat = new ProceduralSkyMaterial
        {
            SkyTopColor = new Color(0.35f, 0.5f, 0.72f),
            SkyHorizonColor = new Color(0.75f, 0.82f, 0.9f),
            GroundHorizonColor = new Color(0.35f, 0.38f, 0.42f),
        };
        var env = new Godot.Environment();
        env.BackgroundMode = Environment.BGMode.Sky;
        env.Sky = new Sky { SkyMaterial = skyMat };
        env.AmbientLightSource = Environment.AmbientSource.Sky;
        var we = new WorldEnvironment { Environment = env };
        AddChild(we);

        var sun = new DirectionalLight3D
        {
            Position = new Vector3(-5, 8, 4),
            ShadowEnabled = true,
            LightEnergy = 1.4f,
        };
        sun.DirectionalShadowMaxDistance = 60f;
        AddChild(sun);
        sun.RotateX(Mathf.DegToRad(-48f));
        sun.RotateY(Mathf.DegToRad(35f));

        // 床は視野の外まで伸ばし、遠景の端が見えないようにする
        var floor = new MeshInstance3D
        {
            Mesh = new PlaneMesh { Size = new Vector2(300, 300) },
            MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(0.42f, 0.44f, 0.47f), Roughness = 0.9f },
        };
        AddChild(floor);
    }

    private void BuildPlant()
    {
        // ── モータ（緑）: 台座 + 本体 + 放熱フィン + 端子箱 + 軸 ──
        var motorGreen = new StandardMaterial3D { AlbedoColor = new Color(0.18f, 0.62f, 0.34f), Roughness = 0.5f };
        var steel = new StandardMaterial3D { AlbedoColor = new Color(0.62f, 0.65f, 0.7f), Metallic = 0.8f, Roughness = 0.35f };
        var dark = new StandardMaterial3D { AlbedoColor = new Color(0.25f, 0.27f, 0.3f), Roughness = 0.7f };

        AddBox(new Vector3(-2.2f, 0.15f, 0f), new Vector3(1.8f, 0.3f, 1.0f), dark);          // 台座
        AddCyl(new Vector3(-2.2f, 1.0f, 0f), 0.5f, 1.7f, motorGreen, rotZ: 90);              // 本体
        AddCyl(new Vector3(-3.1f, 1.0f, 0f), 0.52f, 0.12f, dark, rotZ: 90);                  // 後端蓋
        AddBox(new Vector3(-2.2f, 1.62f, 0f), new Vector3(0.45f, 0.28f, 0.4f), dark);        // 端子箱
        for (int i = 0; i < 7; i++)
            AddBox(new Vector3(-2.9f + i * 0.24f, 1.52f, 0f), new Vector3(0.05f, 0.2f, 1.05f), motorGreen); // フィン
        AddCyl(new Vector3(-1.05f, 1.0f, 0f), 0.09f, 0.5f, steel, rotZ: 90);                 // 軸

        // ── ポンプ（青灰）: 台座 + ボリュート + 吸込/吐出 ──
        var pumpBlue = new StandardMaterial3D { AlbedoColor = new Color(0.3f, 0.42f, 0.6f), Roughness = 0.5f };
        AddBox(new Vector3(0.2f, 0.15f, 0f), new Vector3(1.2f, 0.3f, 0.9f), dark);           // 台座
        AddCyl(new Vector3(0.2f, 0.95f, 0f), 0.55f, 0.5f, pumpBlue, rotZ: 90);               // ボリュート
        AddCyl(new Vector3(-0.55f, 0.95f, 0f), 0.16f, 0.5f, steel, rotZ: 90);                // 吸入管
        AddCyl(new Vector3(0.2f, 1.55f, 0f), 0.14f, 0.7f, steel);                            // 吐出立上り

        // ── タンク（黄）＋支柱 ──
        var tankYellow = new StandardMaterial3D { AlbedoColor = new Color(0.78f, 0.68f, 0.3f), Roughness = 0.6f };
        AddCyl(new Vector3(3.2f, 1.35f, 0f), 1.0f, 2.1f, tankYellow);
        AddCyl(new Vector3(3.2f, 2.48f, 0f), 1.0f, 0.16f, tankYellow);                       // 天板リム
        for (int i = 0; i < 4; i++)
        {
            float a = Mathf.DegToRad(45 + i * 90);
            AddBox(new Vector3(3.2f + 0.75f * Mathf.Cos(a), 0.15f, 0.75f * Mathf.Sin(a)), new Vector3(0.14f, 0.3f, 0.14f), dark);
        }

        // ── 配管（ポンプ吐出 → タンク顶部）: 立上り → 水平 → 下り ──
        var pipeGray = new StandardMaterial3D { AlbedoColor = new Color(0.55f, 0.57f, 0.6f), Metallic = 0.7f, Roughness = 0.4f };
        AddCyl(new Vector3(1.05f, 1.9f, 0f), 0.12f, 0.6f, pipeGray);                         // 立上り2
        AddCyl(new Vector3(2.15f, 2.2f, 0f), 0.12f, 2.0f, pipeGray, rotZ: 90);               // 水平
        AddCyl(new Vector3(3.2f, 2.75f, 0f), 0.12f, 0.7f, pipeGray);                         // タンクへ下り
    }

    private void AddBox(Vector3 pos, Vector3 size, Material mat)
    {
        AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = size }, Position = pos, MaterialOverride = mat, CastShadow = GeometryInstance3D.ShadowCastingSetting.On });
    }

    private void AddCyl(Vector3 pos, float radius, float height, Material mat, float rotZ = 0)
    {
        var m = new MeshInstance3D { Mesh = new CylinderMesh { TopRadius = radius, BottomRadius = radius, Height = height }, Position = pos, MaterialOverride = mat, CastShadow = GeometryInstance3D.ShadowCastingSetting.On };
        if (rotZ != 0) m.RotationDegrees = new Vector3(0, 0, rotZ);
        AddChild(m);
    }

    private async Task CaptureLater()
    {
        // 描画が確実に出るまで少し待つ（swapchain プレゼン後）
        await ToSignal(GetTree().CreateTimer(0.8), SceneTreeTimer.SignalName.Timeout);
        var img = GetViewport().GetTexture()?.GetImage();
        if (img != null)
        {
            var path = ProjectSettings.GlobalizePath("res://poc-snapshot.png");
            img.SavePng(path);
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
