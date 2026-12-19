# uaether 実装進捗

最終更新: 2026-12-20

Phase 1 のタスクごとの実施状況。各タスクの詳細は `progress/` 配下の個別ファイルに記載する。
設計の根拠は [DESIGN.md](DESIGN.md)、ライセンス方針は [LICENSE_POLICY.md](../LICENSE_POLICY.md)。

## タスク一覧

| ID | タスク | 状態 | 詳細 |
|---|---|---|---|
| A | 新規 NuGet 依存のライセンス宣言 | ✅ 完了 | [progress/A-licenses.md](progress/A-licenses.md) |
| B | 設計書 §16 の未決事項 | 🟡 判断済み・ドキュメント反映待ち | [progress/B-design-decisions.md](progress/B-design-decisions.md) |
| C | NodeSet2 エクスポートの XSD 検証 | ⏳ 未着手（方針確定） | [progress/C-nodeset-xsd.md](progress/C-nodeset-xsd.md) |
| D1 | ドライバ抽象層 | ✅ 完了 | [progress/D1-driver-abstractions.md](progress/D1-driver-abstractions.md) |
| D2 | Modbus TCP ドライバ | ✅ 完了 | [progress/D2-modbus-driver.md](progress/D2-modbus-driver.md) |
| D3 | Virtual ドライバ | ✅ 完了 | [progress/D3-virtual-driver.md](progress/D3-virtual-driver.md) |
| D4 | OPC UA サーバーホスト | 🟡 初期実装済み（Object / Variable 対応、残課題あり） | [progress/D4-ua-server.md](progress/D4-ua-server.md) |
| D5 | gRPC API | ⏳ 未着手（コード生成設定は完了） | [progress/D5-grpc-api.md](progress/D5-grpc-api.md) |
| D6 | appsettings の設定スキーマ | ⏳ 未着手 | [progress/D6-appsettings-schema.md](progress/D6-appsettings-schema.md) |
| D7 | エンドツーエンド統合テスト | ⏳ 未着手（Phase 1 完了条件） | [progress/D7-integration-test.md](progress/D7-integration-test.md) |
| E | 軽微な技術的残課題（ライセンスチェック） | ✅ 完了 | [progress/E-misc.md](progress/E-misc.md) |

## 検証状態

- ビルド: `dotnet build uaether.slnx` 警告 0・エラー 0
- テスト: 全 85 件成功（Drivers 47 / AddressSpace 16 / Transforms 5 / Server 17）
- ライセンス: `pwsh build/check-licenses.ps1` 29 依存で合格

## 次に取り組む順

1. **D4 の残課題** NodeClass / カスタム型の公開と NodeIdMap 永続化
2. **B** DESIGN.md / THIRD-PARTY-NOTICES への判断・依存の反映
3. **D5** gRPC API
4. **D6** appsettings スキーマ
5. **C** NodeSet2 公式 XSD 検証テスト
6. **D7** 統合テスト（Phase 1 出口条件）
