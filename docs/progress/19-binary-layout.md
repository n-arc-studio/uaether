# Issue #19: 構造体型の基礎（IBinaryLayout / エンコード / デコード / エンディアン / 単一ノードモード A）

状態: ✅ 完了（2026-12-24）

Phase 1 の残課題 #19 を、サブ Issue T1〜T5（#42〜#46）に分割して実装した。

| サブ Issue | 内容 | commit |
| --- | --- | --- |
| #42 (T1) | Core バイナリレイアウトエンジン（スカラー・エンディアン 4 種・アライメント） | `eb39145` |
| #43 (T2) | ネスト・配列・循環検知・ガードレール | `39dbfcc` |
| #44 (T3) | 宣言 → レイアウトコンパイル（AddressSpace） | `db97d18` |
| #45 (T4) | 単一ノードモード A 統合（Server / Drivers） | `85cd5cd` |
| #46 (T5) | 本ドキュメント + 全体検証 | 本 commit |

## 実装内容

### Uaether.Core（T1 / T2）

- `StructureValue`（`StructureValue.cs`）: 構造体値の内部表現。フィールドを宣言順に保持し、
  名前 / 添字でアクセス。構造体的等価（ネスト構造体・配列再帰）を実装。
- `BinaryLayout : IBinaryLayout`（`BinaryLayout.cs`）: バイト列 ⇄ `StructureValue` の変換を
  `Uaether.Core` に 1 箇所実装（→ §4.5.4「Driver に分散させない」）。
  - スカラー全型: Boolean / SByte / Byte / Int16 / UInt16 / Int32 / UInt32 / Int64 / UInt64 /
    Float / Double / DateTime / String / ByteString
  - `ByteOrder` 4 種（32bit 正規形 A B C D 基準）:
    BigEndian = ABCD / LittleEndian = DCBA / LittleEndianWordSwapped = BADC / BigEndianWordSwapped = CDAB
  - `Packing`: None（パック）/ Natural（C 系アライメント、`SizeOf` に末尾パディング含む）
  - ネスト構造体（レイアウト参照の再帰）、固定長配列（多次元は row-major 平坦化）、
    可変長配列（`ArrayLength = 0` → 読み取り時に解決した要素数でサイズ済みレイアウトを再生成）
  - 循環参照はレイアウト構築時に拒否（構築中パスの参照照合）
  - ガードレール（`BinaryLayoutLimits`、設定可、超過は暗黙に切り詰めずエラー → §4.5.2）:
    ネスト深さ 8 / フィールド数 256 / 1 次元長 10,000 / 総要素数 100,000 / バイナリサイズ 1 MB
  - バッファ不足・不正値は例外ではなく `LayoutDecodeResult.Fail`（品質 Bad へ変換）

### Uaether.AddressSpace（T3）

- `StructureLayoutCompiler`（`StructureLayoutCompiler.cs`）:
  `StructureTypeDeclaration` + `AddressSpaceModel` → `StructureLayoutDefinition` の型解決。
  - フィールド `DataType` のスカラー名 / カスタム構造体 / 列挙型（UA wire 上 Int32）を解決
  - `ValueRank` / `ArrayDimensions` を配列レイアウトへ変換。具名配列型
    （`BaseType` + `ValueRank ≥ 1`）は要素型定義 + 配列長で返す
  - 未知型・循環・ガードレール超過は診断に列挙（暗黙に黙らない）
  - `ByteOrder` 文字列対応: `Mixed`（三菱 MC の 16bit ペア）= `LittleEndianWordSwapped`（→ §4.5.4）
  - `Packing` 文字列対応: `Packed` ≈ `None`、`Natural`
- 併せて `SugarParser` の `Field` 要素の名前空間解決バグを修正（`uaether:Field` が読めない問題）。

### Uaether.Server / Drivers.Abstractions（T4）

- `NodeMapping` に `Layout` / `Decode` / `Packing` を追加し、`DriverMappingDeclaration` から伝達。
- `StructureValueCodec`（`src/Uaether.Server/StructureValueCodec.cs`）:
  宣言からレイアウトを起動時 1 回解決し、読み書き両経路で共有するモード A の Codec。
  - 読み: ドライバの raw bytes（`Byte[]`）→ `StructureValue`。
    デコード失敗は `StatusCode.BadDecodingError`（前回有効値の保持はバインディング層の既存機構）
  - 書き: `StructureValue` → 1 ブロックの `byte[]` へエンコードしドライバへ 1 回で送出
    （部分書き込みなし → §4.5.3 A）
  - 具名配列型（`CountAddress` 解決が前提）はモード A では固定サイズに解決できないため
    起動時に明示的に失敗させる（設定ミスは起動時に落とす原則）
- `UaetherNodeManager` 配線: 読みは変換パイプライン**前**にデコード、書きはパイプライン**前**に
  エンコード（パイプラインはスカラー変換のまま構造体にも適用可能）。

## 設計判断

- **`StructureValue` を内部表現にする**: UA クライアントへのカスタム構造体の実体
  （`StructureTypeState` / Encoding ノード）は Issue #4 の範囲。本 Issue は内部表現 + 往復まで。
- **`DateTime` = Int64（UA エポック 1601-01-01 基準 100 ns tick）**: UA Binary 準拠。
- **デバイスレイアウトの `String` は固定長のみ**: `IBinaryLayout.SizeOf` が固定サイズを
  要求するため。NUL パッド、デコード時 NUL 除去 + トリム、切り詰めはエラー。
  既定 1024 文字（`StructureLayoutCompilerOptions.StringFixedLength` で設定可 → §4.5.6）。
- **`Mixed` = `LittleEndianWordSwapped`**: 三菱 MC の 16bit ペア順（→ §4.5.4）。
- **`Bad_DecodingError` は code 7（0x80070000）**: 当初 117 と誤って定義していたが、
  OPC SDK の `Opc.Ua.StatusCodes.BadDecodingError` との照合テストで検出し修正した
  （uaether が独自コードを発明しない原則 → §4.1）。照合テストは `StructureValueCodecTests` に常設。
- **モード A のノード値は `StructureValue`**: UA クライアント経由の転送は #4 で対応するため、
  読み書き検証は Server / Drivers 共有の Codec 層で実施（Issue #19 完了条件）。

## 検証結果（2026-12-24）

- リストア: `dotnet restore uaether.slnx` 合格
- ビルド: `dotnet build uaether.slnx -c Release` 警告 0・エラー 0（TreatWarningsAsErrors）
- テスト: `dotnet test uaether.slnx -c Release` **224 件成功**
  （Core 66 / AddressSpace 54 / Drivers 47 / Server 52 / Transforms 5）
  - 新規: `BinaryLayoutTests`（スカラー往復・エンディアン 4 種・Packing・ネスト・配列・
    循環拒否・ガードレール）、`StructureLayoutCompilerTests`（`factory-basic.xml` 全型・
    ByteOrder / Packing 文字列・失敗診断）、`StructureValueCodecTests` 27 件
    （BigEndian / LittleEndian / LittleEndianWordSwapped / BigEndianWordSwapped / Mixed の
    読み書き・往復・ネスト・固定長配列・失敗系・SDK ステータスコード照合）
- ライセンス: `pwsh build/check-licenses.ps1` 30 依存で合格（新規依存なし）

## 関連 / 残課題

- Issue #4: カスタム構造体の OPC UA 実体ノード（`StructureTypeState` / Encoding）と
  クライアント経由の読み書き。モード B / C（フィールドを別ノードへ展開）は未実装（→ §4.5.3）。
- 具名配列型（可変長ブロック）の読み取り: `CountAddress` 解決によるサイズ済みレイアウト生成の
  ドライバ連携は未実装（エンジンの API は T2 で用意済み）。
- Modbus / Virtual ドライバの構造体ブロック読み書き対応は各ドライバ側の Issue で扱う。
