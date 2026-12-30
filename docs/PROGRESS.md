# uaether 実装進捗

最終更新: 2026-12-30（リリースパイプライン実走: v0.2.0-canary.4 で MSI / AppImage / Docker を公開）

Phase 1 のタスクごとの実施状況。各タスクの詳細は `progress/` 配下の個別ファイルに記載する。
設計の根拠は [DESIGN.md](DESIGN.md)、ライセンス方針は [LICENSE_POLICY.md](../LICENSE_POLICY.md)。

## タスク一覧

| ID | タスク | 状態 | 詳細 |
| --- | --- | --- | --- |
| A | 新規 NuGet 依存のライセンス宣言 | ✅ 完了 | [progress/A-licenses.md](progress/A-licenses.md) |
| B | 設計書 §16 の未決事項 | ✅ 完了（Phase 1 の 4 判断を反映） | [progress/B-design-decisions.md](progress/B-design-decisions.md) |
| C | NodeSet2 エクスポートの XSD 検証 | ✅ 完了（公式 XSD 取り込み・検証テスト追加） | [progress/C-nodeset-xsd.md](progress/C-nodeset-xsd.md) |
| D1 | ドライバ抽象層 | ✅ 完了 | [progress/D1-driver-abstractions.md](progress/D1-driver-abstractions.md) |
| D2 | Modbus TCP ドライバ | ✅ 完了 | [progress/D2-modbus-driver.md](progress/D2-modbus-driver.md) |
| D3 | Virtual ドライバ | ✅ 完了 | [progress/D3-virtual-driver.md](progress/D3-virtual-driver.md) |
| D4 | OPC UA サーバーホスト | 🟡 初期実装済み（Object / Variable / Method / ObjectType / VariableType / ReferenceType 対応、残課題あり） | [progress/D4-ua-server.md](progress/D4-ua-server.md) |
| D5 | gRPC API | ✅ 完了（WatchProgress / FleetService 最小実装 / UaetherError / Import NodeSet2・CSV） | [progress/D5-grpc-api.md](progress/D5-grpc-api.md) |
| D8 | Web UI（Blazor）で動作確認 | ✅ 初期実装済み（ノード単位編集 UI 追加） | [progress/D8-web-ui.md](progress/D8-web-ui.md) |
| D6 | appsettings の設定スキーマ | ✅ 完了（JSON Schema + 起動時検証） | [progress/D6-appsettings-schema.md](progress/D6-appsettings-schema.md) |
| D7 | エンドツーエンド統合テスト | ✅ 完了（Phase 1 出口条件、コア + 横断 5 シナリオ） | [progress/D7-integration-test.md](progress/D7-integration-test.md) |
| E | 軽微な技術的残課題（ライセンスチェック） | ✅ 完了 | [progress/E-misc.md](progress/E-misc.md) |
| R | リリースパイプライン（MSI / AppImage / Docker / 署名付きマニフェスト） | ✅ 完了（v0.2.0-canary.4 でタグ push 実走済み） | [RELEASE.md](RELEASE.md) |
| 21 | Event 型 / EventFilter / Retain / Alarm & Condition / ヒストリカルイベント（Phase 4 先行実装） | 🟡 実装・テスト済み（ConditionRefresh / 履歴ページングは残課題） | [progress/21-events.md](progress/21-events.md) |

## 検証状態

- TFM: net10.0（LTS）へ更新済み（`Directory.Build.props` 一元化 / CI `10.0.x`）
- ビルド: `dotnet build uaether.slnx` 警告 0・エラー 0
- テスト: 401 件成功（Core 100 / Audit 14 / Drivers 47 / AddressSpace 66 / Server 78 / Transforms 5 / Host 58 / Integration 5 / Security 28）。
  Integration の 5 件は `Uaether.IntegrationTests`（→ Issue #14 / #47 / #49 / #52）で、
  コアシナリオ 1 件（Modbus TCP スレーブ値変化 → UA MonitoredItem で受信）と横断 4 件
  （Method 方式 A / ApplyEdit Add→Undo / Outbound Clamp Reject / デバイス切断→Bad 品質）。
  `dotnet test uaether.slnx`（CI build ジョブ）に含む。
  Audit の 14 件は `Uaether.Audit.Tests`（→ Issue #3）で、SQLite 追記／検索、SHA-256 ハッシュチェーンの
  検証と改ざん検知、Purge の保護種別、秘匿値マスキングを検証する。
  AddressSpace の 66 件には NodeSet2 エクスポート／ロードと糖衣⇄NodeSet2 往復テスト 5 件（`Trait("Category","NodeSet2")`、→ Issue #18 / #1）、型ノード検証 8 件（→ Issue #1）、公式 `UANodeSet.xsd` との整合検証 3 件（`Trait("Category","Schema")`、→ Issue #13）を含む。
  Server.Tests の 78 件には `MonitoredItemIntegrationTests` 8 件、`TypeNodeIntegrationTests` 6 件、`CustomTypeNodeIntegrationTests` 7 件、`AuditIntegrationTests` 1 件、`BackpressureIntegrationTests` 2 件（→ Issue #28、Critical で `Bad_ServerTooBusy` 拒否 / Warning で Sampling 間引き）、`AuthorizationIntegrationTests` 4 件（→ Issue #32、匿名 Read のみの Write/Method が `BadUserAccessDenied`、Read+Write+Call で Good）、`EventIntegrationTests` 5 件（→ Issue #21、EventFilter 受信 / `OfType` 絞り込み / Retain 再配信 / `AlarmLimits` 逸脱の条件イベント / `Events = true` 履歴読み取り）を含む。
  Security の 28 件は `Uaether.Security.Tests`（→ Issue #32）で、PBKDF2 ハッシュのラウンドトリップと定数時間検証、認可サービス（Admin 全権 / Read のみは Write 拒否 / 匿名フォールバック）、AES-GCM 秘密保護（平文非混入・鍵欠落 fail-fast）、秘密ストアのマスク表示、証明書信頼ストアの承認フローを検証する。
  Host.Tests の 58 件には `ResourceMonitorTests` 6 件・`MetricsRendererTests` 2 件（→ Issue #28、水位判定と Prometheus ゲージ出力）、
  `DataPathsTests` 5 件（→ [RELEASE.md](RELEASE.md)、相対設定パスを実行ファイル基準／サービス時は ProgramData 基準に解決し、絶対パスはそのまま使うこと）を含む。
  Host.Tests の 41 件には gRPC 残課題（→ Issue #9 / #10 / #11）の `GrpcErrorMapperTests`・`CallProgressTrackerTests`・`ImportTests`、NodeIdMap 永続化の再起動シミュレーション 3 件（→ Issue #5）、設定検証 6 件（→ Issue #12）、監査ログ出力 4 件（→ Issue #3）を含む。
  Subscription / MonitoredItem（#20）の subscribe・Deadband・Queue・Sampling 交渉・Delete・Transfer がすべて green。
  型ノード（#1）の HasSubtype 接続・IsAbstract / InverseName / Symmetric 反映がすべて green
  カスタム Structure / Enumeration（#4）の実体 DataType ノード・Default Binary エンコーディング・DataTypeDefinition・構造体値（ExtensionObject）読み書き往復がすべて green
  Core.Tests の 100 件には `NodeId` / `StatusCode` / `DataValue` / `QualifiedName` の単体テスト（→ Issue #15）を含む。
- ライセンス: `pwsh build/check-licenses.ps1` 49 依存で合格
- GUI: `dotnet run --project src/Uaether.Host` → `http://localhost:5000` で
  ダッシュボード（ライブ値・メソッド実行）・デバイス接続切替・アドレス空間 XML 編集／適用を確認済み
- リリース: タグから MSI / AppImage / Docker を生成する `.github/workflows/release.yml` を追加。
  ローカル検証は MSI 41.6 MB（`wix msi validate -sice ICE38` 合格、サービス登録を Windows Installer COM で確認）、
  AppImage 47.2 MB（Linux コンテナでビルドし `--appimage-extract-and-run` で `/healthz`・`/readyz`・4840 リッスン・
  `UAETHER_DATA_HOME` へのデータ書込みを確認）、Docker イメージ（非 root・HEALTHCHECK healthy・データは `/app/data` に集約）。
  `build/sign-release.ps1` の Ed25519 署名は生成時の自己検証と `update-manifest.schema.json` 検証に合格。
  **タグ push による本番パイプラインは v0.2.0-canary.4 で実走済み**（MSI / AppImage / SHA256SUMS を
  GitHub Release、イメージを ghcr.io に公開。`UAETHER_UPDATE_SIGNING_KEY` 未設定のため署名マニフェストのみスキップ）。詳細は [RELEASE.md](RELEASE.md)

## 次に取り組む順

残課題は GitHub Issues（n-arc-studio/uaether #1〜#92）に起票済み。
ラベルは領域別（`uaether:ua-server` / `web-ui` / `grpc` / `test` / `config` / `docs` / `security`）
と優先度（`priority:high` / `medium` / `low`）。

### Issue と DESIGN.md の対応表

DESIGN.md §15 の Phase に対応する Issue 番号（#18 以降は DESIGN.md 棚卸しで追加起票）。

| Phase | 内容 | Issue |
| --- | --- | --- |
| Phase 1 | NodeSet2 内部表現化 / 糖衣⇄NodeSet2 往復 | #18 |
| Phase 1 | 構造体型の基礎（IBinaryLayout / エンディアン / モード A） | #19 |
| Phase 1 | Subscription / MonitoredItem（Sampling / Deadband / Queue / Transfer） | #20 |
| Phase 1 | Method / ObjectType / NodeIdMap 永続化 | #1, #5 |
| Phase 2 | Godot 4 クライアント（PoC ゲート、ISceneHost、glTF） | #34 |
| Phase 2 | 変換エディタ / パイプラインフォーム編集 | #7 |
| Phase 2 | 多言語基盤（i18n / RTL / UA SupportedLocales） | #33 |
| Phase 3 | プロトコル拡充（S7comm / MC / FINS / EtherNet-IP / RTU+IBus / UA Client） | #25 |
| Phase 4 | Event 型 / EventFilter / Retain / Alarm & Condition | #21（🟡 実装・テスト済み、ConditionRefresh / 履歴ページング残課題） |
| Phase 4 | IHistoryStore（SQLite）+ HistoryRead | #22 |
| Phase 4 | コンパニオンモデル対応（§4.7） | #23 |
| Phase 4 | FileNode / IFileTransferDriver | #24 |
| Phase 5 | OPC UA Call / 方式 A・B（方式 A 実装済み） | #2（方式 C 含む） |
| Phase 6 | スクリプトエンジン / スクリプトドライバ / `<Script>` / サンドボックス | #26 |
| Phase 7 | OTA（UpdateAgent / A/B / 署名検証） | #27 |
| Phase 8 | 自己診断（ServerStatus / /healthz / /metrics / Backpressure） | #28（✅ 完了） |
| Phase 8 | 時刻同期（NTP / 二重タイムスタンプ / UTC） | #29 |
| Phase 8 | バックアップ / リストア / DR | #30 |
| Phase 8 | 規制対応（21 CFR Part 11 / IWA-10） | #31 |
| Phase 8 | 権限モデル / 秘密情報 / 証明書ライフサイクル | #32（✅ 完了） |
| Phase 8 | uaether-cli 各サブコマンド | #35 |
| Phase 8 | HMI 運用要件（kiosk / レポート / ライセンス認証） | #39 |
| Phase 9 | Fleet Manager 統合管理（§5.6） | #36 |
| Phase 10 | ノースバウンド（WAL / MQTT / Kafka 等） | #37 |
| Phase 10 | リバース接続（§8.4.13） | #38 |
| 非機能 | 負荷検証 / HIL / 容量計算ツール（§13） | #40 |
| 横断 | gRPC 残（WatchProgress / UaetherError / Import 形式） | #9, #10, #11（✅ 完了） |
| 横断 | Web UI 残（Add UI / Undo/Redo / Babylon.js） | #6, #8 |
| 横断 | 監査ログ基盤 / TLS | #3, #16 |
| 横断 | D6 appsettings スキーマ / C XSD 検証 / D7 統合テスト | #12, #13, #14（✅ 完了） |
| 横断 | Core.Tests 警告解消 / B 設計判断反映 | #15, #17（✅ 完了） |

#### Web UI（React SPA）移行 Issue（UIUX.md 監査、2026-12-24）

`docs/UIUX.md` の全要求を Phase A〜E の実装タスク粒度で #53〜#92 に追加起票。
設計根拠は DESIGN.md §12.3（Web 管理コンソール）/ §9.8（Web UI 認証）/ §12.8（AI アシスタント）。

| Phase | 内容 | Issue |
| --- | --- | --- |
| A — 基盤 | SPA 基盤 / REST+SignalR / 認証 / 初期管理者 | #53〜#56 |
| B — 安全・即効 | ステータスカード / ライブ値表 / 書込 / メソッド確認 / デバイス / 適用フロー | #57〜#63 |
| C — 編集体験 | ノード詳細 / ドライバ割当 / ツリー操作 / Monaco / 監査ビュー / 検索 | #64〜#69 |
| D — 機能拡張 | 引数・単位・トレンド / 型・Operation・CSV / ユーザー管理・4 目 / 運用診断系（O）/ ノースバウンド（N）/ スクリプト（S） | #70〜#90 |
| E — AI 支援 | AI MVP（ガードレール）/ RAG・診断・設定生成 | #91〜#92 |

### 当面の着手順（Phase 1 完了が最優先）

1. **#20** Subscription / MonitoredItem（Phase 1 完了条件に直結）→ ✅ 完了
2. **#18** NodeSet2 内部表現化（§4.1 の基本方針）→ ✅ 完了（[progress/18-nodeset2-internal.md](progress/18-nodeset2-internal.md)）
3. **#19** 構造体型の基礎 → 📐 設計確定（[progress/19-structure-basics.md](progress/19-structure-basics.md)）。#4 を取り込み
4. **#1** ObjectType / VariableType 等の公開 → ✅ 完了（DataType は #4 に分離）
5. **#6** ノード追加（Add）UI と Undo/Redo → ✅ 完了（#48 / #50 / #51）
6. **#14** 統合テスト（Phase 1 出口条件）→ ✅ 完了（#47 / #49 / #52、2026-12-24）

→ **Phase 1 の出口条件を達成**（#6 / #14 クローズ）。Phase 1 後片付け（#5 / #12 / #13 / #15 / #17）も完了（2026-12-24）。

7. **#21** Event 型 / EventFilter / Retain / Alarm & Condition / ヒストリカルイベント（Phase 4 先行実装）
   → 🟡 実装・テスト済み（2026-12-29、[progress/21-events.md](progress/21-events.md)）。
   残課題は ConditionRefresh / 履歴の ContinuationPoint ページング / アラームの Ack。

次は Phase 2（#34 Godot PoC ゲート）または横断残課題（#6 Web UI / #16 TLS）、
または #21 の残課題（ConditionRefresh / 履歴ページング）。

**Web UI（React SPA）移行トラック**（2026-12-24 起票 #53〜#92、要求一覧 `docs/UIUX.md`）:
Phase A の #54（REST/SignalR）→ #55 / #56（認証）が移行の前提。なお #57〜#63（安全・即効）は現行 Blazor でも先行実装可能。
