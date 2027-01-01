namespace UaetherGodot;

using System.Threading.Tasks;
using Godot;

/// <summary>
/// Godot ネイティブの完全 UI（HTML モック godot-ui-preview.html の 1:1 実装）:
/// メニューバー / ツールバー / ツリー / 詳細パネル / 3D（実プラント）/ 下部タブ / ステータスバー。
/// PoC（§5.5.4）: 静的表示まで。gRPC 購読・編集セッション接続は次段階。
/// </summary>
public partial class Main : Control
{
    private static readonly Color Bg = new(0.063f, 0.071f, 0.094f);
    private static readonly Color Panel = new(0.102f, 0.118f, 0.157f);
    private static readonly Color Panel2 = new(0.133f, 0.153f, 0.204f);
    private static readonly Color Border = new(0.188f, 0.216f, 0.282f);
    private static readonly Color Text = new(0.902f, 0.914f, 0.941f);
    private static readonly Color Dim = new(0.545f, 0.576f, 0.655f);
    private static readonly Color Accent = new(0.298f, 0.765f, 0.541f);
    private static readonly Color Warn = new(0.910f, 0.725f, 0.243f);
    private static readonly Color Bad = new(0.937f, 0.353f, 0.353f);

    public override void _Ready()
    {
        GetWindow().Title = "uaether — アドレス空間編集（Godot 4 / .NET）";
        SetAnchorsPreset(LayoutPreset.FullRect);
        Theme = BuildTheme();

        AddChild(new ColorRect { Color = Bg });
        ((ColorRect)GetChild(0)).SetAnchorsPreset(LayoutPreset.FullRect);

        var v = new VBoxContainer();
        v.SetAnchorsPreset(LayoutPreset.FullRect);
        v.AddThemeConstantOverride("separation", 0);
        AddChild(v);

        v.AddChild(BuildMenuBar());
        v.AddChild(BuildToolbar());

        // ── 中央 3 ペイン（ツリー | 3D | 詳細）──
        var split = new HSplitContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        split.AddThemeConstantOverride("separation", 0);
        v.AddChild(split);

        var split2 = new HSplitContainer { SizeFlagsVertical = SizeFlags.ExpandFill, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        split2.AddThemeConstantOverride("separation", 0);
        split.AddChild(BuildTree());
        split2.SplitOffsets = new[] { -340 };
        split.AddChild(split2);
        split.SplitOffsets = new[] { 300 };

        split2.AddChild(BuildViewport());
        split2.AddChild(BuildDetail());

        // ── 下部タブ ──
        v.AddChild(BuildDock());

        // ── ステータスバー ──
        v.AddChild(BuildStatusBar());

        _ = CaptureLater();
    }

    // ───────────────────────── UI ビルダー ─────────────────────────

    private static MenuBar BuildMenuBar()
    {
        var bar = new MenuBar();
        void AddMenu(string title, PopupMenu popup) { bar.AddChild(popup); popup.Name = title; }

        var file = new PopupMenu();
        file.AddItem("インポート…（XML / CSV / XLSX）");
        file.AddItem("エクスポート…");
        file.AddSeparator();
        file.AddItem("終了", (int)'Q');
        AddMenu("ファイル(F)", file);

        var edit = new PopupMenu();
        edit.AddItem("Undo", (int)'Z', Key.Ctrl);
        edit.AddItem("Redo", (int)'Y', Key.Ctrl);
        edit.AddSeparator();
        edit.AddItem("ノード作成 / 複製 / 削除");
        AddMenu("編集(E)", edit);

        var view = new PopupMenu();
        view.AddCheckItem("ライブ追従");
        view.AddCheckItem("グリッド表示");
        AddMenu("表示(V)", view);

        var help = new PopupMenu();
        help.AddItem("uaether について");
        AddMenu("ヘルプ(H)", help);
        return bar;
    }

    private Control BuildToolbar()
    {
        var panel = new Panel();
        panel.CustomMinimumSize = new Vector2(0, 40);
        var h = new HBoxContainer();
        h.SetAnchorsPreset(LayoutPreset.FullRect);
        h.AddThemeConstantOverride("separation", 6);
        h.Position = new Vector2(10, 5);
        panel.AddChild(h);

        h.AddChild(MkBtn("インポート"));
        h.AddChild(MkBtn("エクスポート"));
        h.AddChild(MkBtn("検証"));
        var apply = MkBtn("適用");
        var green = new StyleBoxFlat { BgColor = new Color(0.18f, 0.49f, 0.36f) };
        green.SetCornerRadiusAll(4);
        apply.AddThemeStyleboxOverride("normal", green);
        h.AddChild(apply);
        h.AddChild(MkBtn("↩ Undo"));
        h.AddChild(MkBtn("↪ Redo"));

        var search = new LineEdit { Text = "ノード検索 🔍", CustomMinimumSize = new Vector2(170, 0) };
        h.AddChild(search);

        var status = new Label { Text = "🟢 opc.tcp://192.168.1.20:4840 ・ gRPC ・ rev 42", SizeFlagsHorizontal = SizeFlags.ExpandFill, HorizontalAlignment = HorizontalAlignment.Right };
        status.AddThemeColorOverride("font_color", Dim);
        h.AddChild(status);
        h.AddChild(MkBtn("モード: 単独 GW 接続"));
        return panel;
    }

    private static Tree BuildTree()
    {
        var tree = new Tree { CustomMinimumSize = new Vector2(300, 0) };
        tree.HideRoot = true;
        var root = tree.CreateItem();

        TreeItem Mk(TreeItem? parent, string text, Color? c = null)
        {
            var it = tree.CreateItem(parent);
            it.SetText(0, text);
            if (c.HasValue) it.SetCustomColor(0, c.Value);
            return it;
        }

        var line = Mk(root, "📁 Line01");
        var motor = Mk(line, "📁 Motor");
        Mk(motor, "🟢 RPM", Accent); var selTemp = Mk(motor, "🔴 Temp", Bad);
        selTemp.Select(0);
        var pump = Mk(line, "📁 Pump");
        Mk(pump, "🟢 Flow", Accent);
        var valve = Mk(line, "📁 Valve");
        Mk(valve, "🟢 Pos", Accent);
        var wh = Mk(root, "📁 倉庫");
        Mk(wh, "🟡 Tank305/Temp", Warn);

        Mk(root, "");
        Mk(root, "右クリック: 作成 / 複製 / 削除", Dim);
        Mk(root, "D&D: 移動（循環は検証拒否）", Dim);
        return tree;
    }

    private static Control BuildViewport()
    {
        var vc = new SubViewportContainer { Stretch = true, SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ExpandFill };
        var sv = new SubViewport();
        vc.AddChild(sv);

        // 空
        var skyMat = new ProceduralSkyMaterial
        {
            SkyTopColor = new Color(0.35f, 0.5f, 0.72f),
            SkyHorizonColor = new Color(0.75f, 0.82f, 0.9f),
            GroundHorizonColor = new Color(0.55f, 0.58f, 0.62f),
        };
        var env = new Godot.Environment();
        env.BackgroundMode = Environment.BGMode.Sky;
        env.Sky = new Sky { SkyMaterial = skyMat };
        env.AmbientLightSource = Environment.AmbientSource.Sky;
        sv.AddChild(new WorldEnvironment { Environment = env });

        var sun = new DirectionalLight3D { Position = new Vector3(-5, 8, 4), ShadowEnabled = true, LightEnergy = 1.4f };
        sv.AddChild(sun);
        sun.RotateX(Mathf.DegToRad(-48f));
        sun.RotateY(Mathf.DegToRad(35f));

        sv.AddChild(new MeshInstance3D
        {
            Mesh = new PlaneMesh { Size = new Vector2(300, 300) },
            MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(0.42f, 0.44f, 0.47f), Roughness = 0.9f },
        });

        var green = new StandardMaterial3D { AlbedoColor = new Color(0.18f, 0.62f, 0.34f), Roughness = 0.5f };
        var blue = new StandardMaterial3D { AlbedoColor = new Color(0.3f, 0.42f, 0.6f), Roughness = 0.5f };
        var yellow = new StandardMaterial3D { AlbedoColor = new Color(0.78f, 0.68f, 0.3f), Roughness = 0.6f };
        var steel = new StandardMaterial3D { AlbedoColor = new Color(0.62f, 0.65f, 0.7f), Metallic = 0.8f, Roughness = 0.35f };
        var dark = new StandardMaterial3D { AlbedoColor = new Color(0.25f, 0.27f, 0.3f), Roughness = 0.7f };

        Box(new Vector3(-2.2f, 0.15f, 0f), new Vector3(1.8f, 0.3f, 1.0f), dark);
        Cyl(new Vector3(-2.2f, 1.0f, 0f), 0.5f, 1.7f, green, 90);
        Cyl(new Vector3(-3.1f, 1.0f, 0f), 0.52f, 0.12f, dark, 90);
        Box(new Vector3(-2.2f, 1.62f, 0f), new Vector3(0.45f, 0.28f, 0.4f), dark);
        for (int i = 0; i < 7; i++) Box(new Vector3(-2.9f + i * 0.24f, 1.52f, 0f), new Vector3(0.05f, 0.2f, 1.05f), green);
        Cyl(new Vector3(-1.05f, 1.0f, 0f), 0.09f, 0.5f, steel, 90);
        Box(new Vector3(0.2f, 0.15f, 0f), new Vector3(1.2f, 0.3f, 0.9f), dark);
        Cyl(new Vector3(0.2f, 0.95f, 0f), 0.55f, 0.5f, blue, 90);
        Cyl(new Vector3(-0.55f, 0.95f, 0f), 0.16f, 0.5f, steel, 90);
        Cyl(new Vector3(0.2f, 1.55f, 0f), 0.14f, 0.7f, steel);
        Cyl(new Vector3(3.2f, 1.35f, 0f), 1.0f, 2.1f, yellow);
        Cyl(new Vector3(3.2f, 2.48f, 0f), 1.0f, 0.16f, yellow);
        Cyl(new Vector3(1.05f, 1.9f, 0f), 0.12f, 0.6f, steel);
        Cyl(new Vector3(2.15f, 2.2f, 0f), 0.12f, 2.0f, steel, 90);
        Cyl(new Vector3(3.2f, 2.75f, 0f), 0.12f, 0.7f, steel);

        var cam = new Camera3D();
        sv.AddChild(cam);
        // SubViewport はまだツリー外なので look_at_from_position を使う
        cam.LookAtFromPosition(new Vector3(6.5f, 4.2f, 7.5f), new Vector3(0.4f, 0.9f, 0f));

        // HUD オーバーレイ（HTML モックと同じ位置）
        var hud = new Label
        {
            Text = "シーン: Main.tscn（実描画）\nVulkan Forward+ ・ モータ→ポンプ→タンク\nTemp 選択中 → M-101（Bad）",
            Position = new Vector2(12, 10),
        };
        hud.AddThemeColorOverride("font_color", new Color(1, 1, 1, 0.85f));
        hud.AddThemeConstantOverride("outline_size", 6);
        hud.AddThemeColorOverride("font_outline_color", new Color(0, 0, 0, 0.7f));
        vc.AddChild(hud);

        void Box(Vector3 pos, Vector3 size, Material mat) =>
            sv.AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = size }, Position = pos, MaterialOverride = mat });
        void Cyl(Vector3 pos, float r, float h, Material mat, float rotZ = 0)
        {
            var m = new MeshInstance3D { Mesh = new CylinderMesh { TopRadius = r, BottomRadius = r, Height = h }, Position = pos, MaterialOverride = mat };
            if (rotZ != 0) m.RotationDegrees = new Vector3(0, 0, rotZ);
            sv.AddChild(m);
        }
        return vc;
    }

    private static Control BuildDetail()
    {
        var panel = new PanelContainer { CustomMinimumSize = new Vector2(340, 0) };
        var scroll = new ScrollContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        panel.AddChild(scroll);
        var v = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        v.AddThemeConstantOverride("separation", 10);
        scroll.AddChild(v);

        Section(v, "ノード詳細 / 編集 — Line01/Motor/Temp",
            ("BrowseName", "Temp"), ("DisplayName", "温度"), ("NodeClass", "Variable"), ("DataType", "Double"),
            ("AccessLevel", "☑ CurrentRead ・ ☑ CurrentWrite"), ("ValueRank", "Scalar"));
        Section(v, "ドライバ割当",
            ("Device", "plc-modbus-001 ・ 🟢 接続"), ("RegType / Addr", "HR : 40010"), ("SrcType / Scale", "Int16 ・ 0.1"), ("Unit / EUI", "°C ・ degC"));
        Section(v, "表示（glTF）",
            ("Model", "models/gauge.gltf"), ("変形", "pos[0,0,0] scale[1,1,1] 品質連動☑"));

        var lv = new PanelContainer();
        v.AddChild(lv);
        var lvb = new VBoxContainer();
        lv.AddChild(lvb);
        lvb.AddChild(Head("ライブプレビュー（gRPC ・ <100ms）"));
        var val = new Label { Text = "42.3 °C" };
        val.AddThemeFontSizeOverride("font_size", 22);
        val.AddThemeColorOverride("font_color", Accent);
        lvb.AddChild(val);
        var q = new Label { Text = "品質: Bad / Timeout ・ ▁▂▃▅▇▆▅▃▂▁（直近60s）" };
        q.AddThemeColorOverride("font_color", Bad);
        lvb.AddChild(q);
        return panel;
    }

    private static Label Head(string t)
    {
        var l = new Label { Text = t };
        l.AddThemeColorOverride("font_color", Dim);
        l.AddThemeFontSizeOverride("font_size", 11);
        return l;
    }

    private static void Section(VBoxContainer parent, string title, params (string k, string v)[] rows)
    {
        var panel = new PanelContainer();
        parent.AddChild(panel);
        var grid = new GridContainer { Columns = 2, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        grid.AddThemeConstantOverride("h_separation", 10);
        grid.AddThemeConstantOverride("v_separation", 6);
        panel.AddChild(grid);
        grid.AddChild(Head(title));
        grid.AddChild(new Label());
        foreach (var (k, v) in rows)
        {
            var kl = new Label { Text = k };
            kl.AddThemeColorOverride("font_color", Dim);
            grid.AddChild(kl);
            grid.AddChild(new LineEdit { Text = v, SizeFlagsHorizontal = SizeFlags.ExpandFill });
        }
    }

    private static Control BuildDock()
    {
        var tabs = new TabContainer { CustomMinimumSize = new Vector2(0, 170) };

        var xml = new TextEdit
        {
            Text = "<Variable browseName=\"Temp\" nodeClass=\"Variable\" dataType=\"Double\" eu=\"degC\">\n" +
                   "  <Driver device=\"plc-modbus-001\" reg=\"HR:40010\" src=\"Int16\" scale=\"0.1\"/>\n" +
                   "  <Display model=\"gauge.gltf\" colorByQuality=\"true\"/>\n" +
                   "</Variable>  // ドラッグ選択で双向同期（§5.2）",
            Editable = false,
        };
        xml.Name = "XML ソース";
        tabs.AddChild(xml);

        var diff = new TextEdit
        {
            Text = "ノード           属性          rev 42（サーバー）        作業コピー\n" +
                   "Motor/Temp     AccessLevel   Read                        Read + Write ◀\n" +
                   "Motor/Temp     scale         0.01                        0.1 ◀",
            Editable = false,
        };
        diff.Name = "差分";
        tabs.AddChild(diff);

        var err = new TextEdit
        {
            Text = "BadConfigInvalid  Tank305/Temp: scale 未設定（変換が恒等になる）— 変換 · 3 行目\n" +
                   "UA0012            Motor/RPM: AccessLevel=Write だが DataType=UInt64 は Transform 不可",
            Editable = false,
        };
        err.Name = "エラー / 警告（2）";
        tabs.AddChild(err);

        var audit = new TextEdit
        {
            Text = "12:34:12  EditNode   Motor/Temp AccessLevel   Read → Read+Write      未適用（作業コピー）\n" +
                   "12:31:02  ApplyEdit  rev 41 → 42             Valve/Pos scale 修正      Applied ・ rev 42",
            Editable = false,
        };
        audit.Name = "監査ログ";
        tabs.AddChild(audit);

        return tabs;
    }

    private static Control BuildStatusBar()
    {
        var panel = new Panel { CustomMinimumSize = new Vector2(0, 26) };
        var h = new HBoxContainer();
        h.SetAnchorsPreset(LayoutPreset.FullRect);
        h.Position = new Vector2(12, 4);
        h.AddThemeConstantOverride("separation", 24);
        panel.AddChild(h);

        void Sb(string t, Color? c = null)
        {
            var l = new Label { Text = t };
            l.AddThemeFontSizeOverride("font_size", 11);
            l.AddThemeColorOverride("font_color", c ?? Dim);
            h.AddChild(l);
        }
        Sb("セッション: tanaka（ConfigEdit ☑ / Write ☑ / ScriptEdit ☐）");
        Sb("編集口: 単独 GW（例外 — 本来の入口は Fleet 経由・§5.6.3）");
        var lat = new Label { Text = "値連動レイテンシ 42ms（PoC <100ms）", SizeFlagsHorizontal = SizeFlags.ExpandFill, HorizontalAlignment = HorizontalAlignment.Right };
        lat.AddThemeFontSizeOverride("font_size", 11);
        lat.AddThemeColorOverride("font_color", Accent);
        h.AddChild(lat);
        Sb("Win x64 Vulkan ・ Godot 4.8 / .NET");
        return panel;
    }

    private static Button MkBtn(string t) => new Button { Text = t };

    // ───────────────────────── テーマ（HTML モックのダーク配色） ─────────────────────────

    private static Theme BuildTheme()
    {
        var theme = new Theme();
        var sys = new SystemFont();
        sys.FontNames = new[] { "Yu Gothic UI", "Meiryo", "MS Gothic" };
        theme.DefaultFont = sys;
        theme.DefaultFontSize = 13;

        StyleBox Flat(Color bg, int radius = 4, Color? borderCol = null)
        {
            var sb = new StyleBoxFlat { BgColor = bg };
            sb.SetCornerRadiusAll(radius);
            if (borderCol.HasValue) { sb.SetBorderWidthAll(1); sb.BorderColor = borderCol.Value; }
            sb.SetContentMarginAll(6);
            return sb;
        }

        theme.SetStylebox("normal", "Button", Flat(Panel2, 4, Border));
        theme.SetStylebox("hover", "Button", Flat(new Color(0.165f, 0.188f, 0.251f), 4, Accent));
        theme.SetStylebox("pressed", "Button", Flat(new Color(0.09f, 0.1f, 0.13f), 4));
        theme.SetColor("font_color", "Button", Text);
        theme.SetColor("font_hover_color", "Button", Text);

        theme.SetStylebox("panel", "Panel", Flat(Panel));
        theme.SetStylebox("panel", "PanelContainer", Flat(Panel, 6));
        theme.SetStylebox("normal", "LineEdit", Flat(new Color(0.09f, 0.1f, 0.13f), 4, Border));
        theme.SetColor("font_color", "LineEdit", Text);

        theme.SetStylebox("normal", "Tree", Flat(new Color(0.102f, 0.118f, 0.157f)));
        theme.SetColor("font_color", "Tree", Text);

        theme.SetStylebox("normal", "TextEdit", Flat(new Color(0.09f, 0.1f, 0.13f)));
        theme.SetColor("default_color", "TextEdit", Text);

        theme.SetStylebox("normal", "MenuBar", Flat(Panel));
        theme.SetColor("font_color", "MenuBar", Text);

        theme.SetStylebox("tab", "TabBar", Flat(Panel2, 4, Border));
        theme.SetStylebox("tab_selected", "TabBar", Flat(new Color(0.165f, 0.188f, 0.251f), 4, Accent));
        theme.SetColor("font_color", "TabBar", Dim);
        theme.SetColor("font_selected_color", "TabBar", Text);

        theme.SetColor("font_color", "Label", Text);
        theme.SetStylebox("tabpanel", "TabContainer", Flat(new Color(0.09f, 0.1f, 0.13f)));
        return theme;
    }

    // ───────────────────────── スナップショット ─────────────────────────

    private async Task CaptureLater()
    {
        await ToSignal(GetTree().CreateTimer(1.0), SceneTreeTimer.SignalName.Timeout);
        var img = GetViewport().GetTexture()?.GetImage();
        if (img != null)
        {
            var path = ProjectSettings.GlobalizePath("res://full-ui.png");
            img.SavePng(path);
            var px = img.GetPixel(img.GetWidth() - 40, img.GetHeight() / 2);
            GD.Print($"[UaetherGodot] full-UI snapshot: {path} ({img.GetWidth()}x{img.GetHeight()}) sample=R{px.R:F2},G{px.G:F2},B{px.B:F2}");
        }
        GetTree().Quit();
    }
}
