# サードパーティライセンス一覧

> **このファイルは CI で自動生成される。手編集しないこと。**
> 生成元：各プロジェクトの `PackageReference` と `docs/DESIGN.md` §7.2 の依存台帳。
> 表示先：インストーラ、Web 管理コンソール、`uaether-cli about --licenses`

## uaether 本体

| 配布物 | ライセンス |
|---|---|
| uaether-core（サーバー） | All rights reserved（利用許諾なし。閲覧のみ） |
| Godot クライアント（自社コード） | All rights reserved（利用許諾なし。閲覧のみ） |
| ドキュメント・スキーマ | CC BY 4.0 |

ソフトウェアの利用条件は `LICENSE` を参照してください。

## 実行時依存（予定）

| 依存 | 用途 | ライセンス | 同梱形式 |
|---|---|---|---|
| .NET 10 Runtime | 実行基盤 | MIT / Apache 2.0 | 自己包含 or 共有 |
| OPCFoundation.NetStandard | UA サーバー / クライアント | MIT | NuGet |
| NModbus 3.0.83 | Modbus TCP / RTU | MIT | NuGet |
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

## Phase 1 で実装済みの実行時依存

`build/check-licenses.ps1` で CI 検査済み（→ [docs/progress/A-licenses.md](docs/progress/A-licenses.md)）。

| 依存 | バージョン | 用途 | ライセンス |
|---|---|---|---|
| OPCFoundation.NetStandard.Opc.Ua / .Server | 1.5.378.210 | OPC UA サーバー | OPC Foundation MIT |
| NModbus | 3.0.83 | Modbus TCP ドライバ | MIT |
| Grpc.AspNetCore | 2.85.0 | gRPC サーバー | Apache-2.0 |
| Grpc.StatusProto | 2.85.0 | `google.rpc.Status` / `UaetherError` | Apache-2.0 |
| Microsoft.Data.Sqlite | 10.0.16 | 設定・監査・履歴 | MIT |
| Serilog（Extensions.Hosting / Settings.Configuration / Sinks.Console） | 10.0.0 / 10.0.1 / 6.1.2 | ロギング | Apache-2.0 |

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
