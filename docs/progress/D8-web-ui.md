# タスク D8: Web UI（Blazor）で動作確認

状態: ✅ 実装済み（Add UI / Undo・Redo 追加、2026-12-24。Godot クライアントは未着手）

## 目的

DESIGN.md §2 の Godot / Web UI は未着手だが、**ユーザーが GUI 上で全機能の動作確認
できる最短経路**として Blazor Server の管理コンソールを実装した。
gRPC API（D5）と同じ `UaetherBackend` を共有し、二重実装を避ける。

## 実装済み

`src/Uaether.Host`（`Microsoft.NET.Sdk.Web`）:

- `UaetherBackend`（シングルトン + `IHostedService`）
  - アドレス空間モデル、ドライバ接続、変換パイプライン、ライブ値、リビジョン管理
  - `ImportXmlAsync`（XSD + セマンティック検証 → ドライバ再接続 → OPC UA 再起動）
  - `WriteAsync`（Outbound 変換経由、→ §4.6.4）
  - `SubscribeValues` / `SubscribeAddressSpace` イベント
- ページ（Interactive Server）
  - `/` ダッシュボード — ノード数 / デバイス状態 / リビジョン / OPC UA 起動状態 / ライブ値表
  - `/devices` — 接続・切断の切替
  - `/addressspace` — ノードツリー（ライブ値表示）+ 糖衣 XML エディタ（検証 / 適用 / リセット）。
    ノード単位編集パネル（選択ノードの Remove（cascade 可）/ Move（親変更）/ Modify（XML 断片で置換））も実装
- ノード追加 UI（Issue #48）— 型別テンプレート（Object / Variable / Method）+ 必須フィールドフォーム
  （BrowseName / DisplayName / DataType / AccessLevel / DeviceId / Address / WriteTarget / WriteValue）。
  NodeId は既存最大 +1 を自動採番。XML 生成は `AddFragmentBuilder`（C# 側）に分離
  （Razor マークアップパーサが XML 入り raw string を誤解釈するため）
- Undo / Redo（Issue #51 / #50）— `UaetherBackend` に XML スナップショット履歴（深さ 50）。
  `ApplyEditAsync` / `ImportXmlAsync` 成功時に適用前スナップショットを push、`UndoAsync` / `RedoAsync`
  は復元時に新リビジョンを発行するため楽観的ロックと整合。ツールバーに Undo / Redo ボタン
  （`CanUndo` / `CanRedo` で有効化）
- `DemoModel`（Virtual ドライバ 5 変数 + Outbound Clamp 付き書き込み可能ノード）

## 残課題

- ~~ノード追加（Add）UI と Undo/Redo~~ → ✅ 実装済み（Issue #6 / #48 / #50、2026-12-24）
- 変換パイプラインのフォーム編集（現状は XML 直編集）
- 監査ログ・4 目承認・権限（→ §12 / §8.4.12）
- Babylon.js による 2D HMI・シーン描画（→ §5.5、`uaether-scene.schema.json` 未消費）
- gRPC / Web の TLS（→ §5.3.2）。Development は平文
- Godot 4 クライアント（3D デジタルツイン）は本タスク外

## 検証結果

- `dotnet build uaether.slnx`: 警告 0・エラー 0
- `dotnet test uaether.slnx`: 全 89 件成功
- ブラウザ動作確認（`http://localhost:5000`）:
  - ダッシュボードで Virtual ドライバの波形が 250ms 周期で更新されることを確認
  - ダッシュボードの「メソッド」表で 停止 / 起動 を実行し、結果 Good と `稼働状態` の STOPPED / RUNNING への切替を確認
  - デバイスページで切断 → Disconnected、再接続 → Connected を確認
  - アドレス空間ページで湿度ノードを追加して適用 → ツリーとライブ値に反映（revision 2）
    を確認。OPC UA サーバーも再起動されたことをログで確認
  - アドレス空間ページで Temperature を削除（revision 2）、Pressure を XML 断片で Modify
    （revision 3）し、ツリー・XML・リビジョンが反映されることを確認
  - （2026-12-24）アドレス空間ページで Demo の子に Humidity（Variable + DriverMapping）を追加
    → ツリー / XML / ライブ値に反映・revision 2・OPC UA 再起動を確認（Issue #48）
  - （2026-12-24）UndoProbe を追加 → Undo で削除（revision 3、Undo 無効 / Redo 有効）→
    Redo で復活（revision 4、Undo 有効 / Redo 無効）を確認（Issue #50）

## 起動方法

```powershell
dotnet run --project src/Uaether.Host
# → http://localhost:5000（Web UI） / opc.tcp://localhost:4840/uaether（OPC UA）
```
