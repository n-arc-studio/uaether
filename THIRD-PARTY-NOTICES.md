# サードパーティライセンス一覧

> **このファイルは CI で自動生成される。手編集しないこと。**
> 生成元：各プロジェクトの `PackageReference` と `docs/DESIGN.md` §7.2 の依存台帳。
> 表示先：インストーラ、Web 管理コンソール、`uaether-cli about --licenses`

## uaether 本体

| 配布物 | ライセンス |
|---|---|
| uaether-core（サーバー） | Business Source License 1.1（Change Date 経過後は Apache License 2.0） |
| Uaether.Drivers.Plugin.Sdk | MIT |
| Godot クライアント（自社コード） | Business Source License 1.1 |
| ドキュメント・スキーマ | CC BY 4.0 |

uaether 本体のライセンス本文は `LICENSE`（BUSL-1.1）、Change License の Apache 2.0 テキストは
`LICENSE-APACHE-2.0`。契約手続は `docs/LICENSING.md`。

## 実行時依存（予定）

| 依存 | 用途 | ライセンス | 同梱形式 |
|---|---|---|---|
| .NET 9 Runtime | 実行基盤 | MIT / Apache 2.0 | 自己包含 or 共有 |
| OPCFoundation.NetStandard | UA サーバー / クライアント | MIT | NuGet |
| NModbus (v4) | Modbus TCP / RTU | MIT | NuGet |
| S7NetPlus (S7.Net) | Siemens S7comm | MIT | NuGet |
| libplctag | EtherNet/IP CIP | MPL 2.0（選択） | ネイティブ動的リンク |
| BACsharp | BACnet/IP | MIT | NuGet |
| MQTTnet | MQTT | Apache 2.0 | NuGet |
| Grpc.AspNetCore / Grpc.Net.Client | gRPC | Apache 2.0 | NuGet |
| Microsoft.Data.Sqlite | 設定・監査・履歴 | MIT | NuGet |
| Serilog | ロギング | Apache 2.0 | NuGet |
| YamlDotNet / JsonSchema.Net | 設定検証 | MIT | NuGet |
| Jint | メソッドスクリプト（既定エンジン） | MIT | NuGet（純 C#） |
| NLua / KeraLua（Lua 5.4） | スクリプトオプション、仮想設備 | MIT | NuGet + ネイティブ |
| ICU（.NET globalization data） | 多言語・多通貨フォーマット | MIT / Unicode | ランタイム同梱 |
| Noto Sans / CJK / Arabic / Thai / Devanagari | 全言語表示 | SIL OFL 1.1 | フォント同梱 |
| HarfBuzz | RTL・連結文字整形 | MIT / OFL | Godot 内蔵 / NuGet |
| Godot Engine 4 | クライアント描画（3D） | MIT | ランタイム同梱 |
| Blazor | Web UI | Apache 2.0 | NuGet |
| Babylon.js | Web 2D HMI | MIT | npm |

## テスト依存

| 依存 | 用途 | ライセンス |
|---|---|---|
| xUnit | テストフレームワーク | MIT |
| coverlet.collector | カバレッジ | MIT |

## フォントライセンス（SIL OFL 1.1）の要点

- 同梱・再配布・商用利用は自由
- **フォント単体を再販売することは不可**
- 変更したフォントは同じライセンスで配布する必要がある
- 文書に埋め込んで配布することは自由（埋め込みフォント自体の再配布も可）

各フォントの著作権表示は `resources/fonts/` 内の各 `LICENSE.txt` に記載されている。
