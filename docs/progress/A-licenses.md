# タスク A: 新規 NuGet 依存のライセンス宣言

状態: ✅ 完了（2026-12-20）

## 内容

LICENSE_POLICY.md ルール 1 に基づき、新規依存のライセンスを確認・宣言した。

| パッケージ | バージョン | ライセンス | 状態 |
|---|---|---|---|
| OPCFoundation.NetStandard.Opc.Ua(.Server) | 1.5.378.210 | OPC Foundation MIT License 1.00（MIT 相当） | 承認・追加済み |
| NModbus | 3.0.83 | MIT（file ライセンス） | 承認・追加済み |
| Grpc.AspNetCore | 2.85.0 | Apache-2.0 | 承認・追加済み |
| Microsoft.Data.Sqlite | 9.0.23 | MIT | 承認・追加済み |
| Serilog.* | 9.0.0 / 6.1.2 | Apache-2.0 | 承認・追加済み |

## 重要な注意

OPC UA パッケージは **1.4.x 系が「OPC REDISTRIBUTABLES Agreement of Use v1.3」で許容リスト外**。
1.5.x 以上を下限として固定し、[LICENSE_POLICY.md](../../LICENSE_POLICY.md) の「既確認の重要依存」に記載済み。ダウングレード禁止。

## 残作業

- THIRD-PARTY-NOTICES.md の「実行時依存」表に上記を追加（→ [B-design-decisions.md](B-design-decisions.md) と併せて実施）
