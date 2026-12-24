# Issue #32: 権限モデル・秘密情報・証明書（§9.2 / §9.4 / §9.5）

状態: ✅ 完了（権限ゲートで Write/Method を拒否、秘密情報は AES-GCM 暗号保存・マスク表示、
証明書信頼ストア実装。Web/gRPC 側の認可と証明書検証の厳格化は残課題、2026-12-24）

DESIGN.md §9.2（権限モデル）/ §9.4（秘密情報の保護）/ §9.5（証明書管理）/ Phase 9。

## 実装内容

### 新規プロジェクト `Uaether.Security`

依存なし（`System.Security.Cryptography` のみ）。Server / Host から参照される。

1. **権限モデル**（`PermissionType.cs` / `Permission.cs`）
   - `PermissionType` enum: `Read` / `Write` / `Call` / `ScriptEdit` / `DriverEdit` /
     `NorthboundEdit` / `AddressSpaceEdit` / `FileRead` / `FileWrite` / `Update` /
     `FleetAdmin` / `Admin`（→ §9.2 の権限種別）。
   - `Permission` record（`Id` / `DisplayName` / `Type`）: `operator.line01.start` のような階層 ID。
     認可判定は主に `Type` で行う。
   - `Role`（`Id` / `DisplayName` / `Permissions: IReadOnlySet<PermissionType>`）: 保持権限の和がロール権限。
   - `UserAccount`（`Id` / `DisplayName` / `RoleIds` / `PasswordHash`）: 平文パスワードは持たない。
2. **パスワードハッシュ**（`IPasswordHasher` / `Pbkdf2PasswordHasher`）
   - `Rfc2898DeriveBytes.Pbkdf2`（SHA256、210,000 回、salt 16B、key 32B）。
   - 格納形式 `pbkdf2$sha256$<iter>$<b64salt>$<b64hash>`（アルゴリズムと反復回数を自己記述）。
   - `Verify` は `CryptographicOperations.FixedTimeEquals`（定数時間比較、タイミング攻撃回避）。
3. **認可サービス**（`IAuthorizationService` / `InMemoryAuthorizationService`）
   - `HasPermission(userId, type)` / `GetPermissions(userId)`（同期 + `*Async`）。
   - ロールとユーザーを構築時に受け取り、ロール権限の和で判定。`Admin` を持つロールは全権限。
   - **未知のユーザー ID と匿名（null / 空 / SDK の `"Anonymous"`）は `anonymousRole`（既定 `Read` のみ）に
     フォールバック**（→ §9.2「匿名は読み取りのみ」）。判定結果はキャッシュ。
4. **秘密情報の保護**（`ISecretProtector` / `AesGcmSecretProtector`）
   - AES-256-GCM。鍵は base64 の 32 バイト鍵ファイル（既定 `data/uaether.key`）から読む。
   - 格納形式 `enc:v1:base64(nonce[12] | tag[16] | ciphertext)`。
   - **鍵ファイル欠落・不正時は `SecretProtectionException` で fail-fast。平文フォールバックなし**（→ §9.4）。
   - `IsProtected` は `enc:v1:` プレフィックスで判定。
5. **秘密ストア**（`ISecretStore` / `FileSecretStore`）
   - `SetSecret` / `TryGet`（復号）/ `TryGetMasked`（`"********"`）/ `GetNames` / `Remove`。
   - JSON ファイル（既定 `data/secrets.json`）に**暗号値のみ**保存。一覧取得はマスク、平文は返さない。
6. **証明書信頼ストア**（`ICertificateTrustStore` / `FileCertificateTrustStore`）
   - `CertificateTrustState`（`Pending` / `Trusted` / `Rejected`）+ `CertificateTrustEntry` record。
   - `AddPending`（未知証明書を承認キューへ）/ `Approve` / `Reject` / `IsTrusted` / `GetPending`。
   - JSON（既定 `data/cert-trustlist.json`）に永続化（→ §9.5「未知証明書は承認待ち」）。

### OPC UA 適用（`UaetherNodeManager`）

- `IAuthorizationService?` をファクトリ経由で注入（null の場合 権限チェックを行わない）。
- `WriteValue`（`OnSimpleWriteValue`、→ §9.2）冒頭で **`Write` 権限なし → `BadUserAccessDenied`**。
  権限チェックを `WriteValueCore` より**前**に置き、拒否時はドライバへ一切到達しない。
- `Call`（→ §8.4.7）冒頭で **`Call` 権限なし → `BadUserAccessDenied`**（`result.StatusCode` にも設定し、
  拒否も監査ログへ記録）。
- `ResolveUserId(context)`: SDK の `ISystemContext.UserId`（文字列）から null / 空 / `"Anonymous"` を
  null（匿名ロール）へ正規化。

### Host 配線（`Program.cs` / `SecurityOptions.cs`）

- DI: `SecurityOptions`（設定 `Uaether:Security`）、`IPasswordHasher`、`IAuthorizationService`、
  `ISecretProtector`、`ISecretStore`、`ICertificateTrustStore`。
- `SecurityOptions.BuildAuthorizationService()`: 設定の権限文字列を `Enum.TryParse<PermissionType>` で
  解決し `InMemoryAuthorizationService` を構築。
- `appsettings.json` / `schemas/uaether-config.schema.json`: `Security` セクション
  （`AnonymousRole` / `Roles[]`（`Id` 必須・`Permissions[]`）/ `Users[]`（`Id`・`PasswordHash` 必須）/
  `KeyFilePath` / `SecretStorePath` / `CertificateTrustListPath`）。既定ロールは
  `anonymous`（Read のみ）/ `operator`（Read,Write,Call）/ `engineer`（+AddressSpaceEdit,ScriptEdit）/ `admin`（Admin）。

## テスト

- `Uaether.Security.Tests`（28 件）:
  - `Pbkdf2PasswordHasherTests`（5）: ラウンドトリップ、誤パスワード拒否、ソルトランダム性、形式、反復回数。
  - `InMemoryAuthorizationServiceTests`（5）: Admin 全権、Read のみは Write 拒否、匿名フォールバック、
    複数ロールの和、未知ユーザー。
  - `AesGcmSecretProtectorTests`（6）: ラウンドトリップ、平文非混入、鍵欠落 fail-fast、`IsProtected`、改ざん検知。
  - `FileSecretStoreTests`（6）: 保存/取得、マスク、平文非混入（ファイル内容）、削除、名前列挙。
  - `FileCertificateTrustStoreTests`（6）: 承認待ち→承認→信頼、拒否、永続化、`GetPending`。
- `AuthorizationIntegrationTests`（Server、4 件）: 本物の OPC UA クライアント経由。
  - 匿名ロール `Read` のみ → `Write` が `BadUserAccessDenied`（ドライバ書き込み 0 回）。
  - 匿名ロール `Read` のみ → `Method` 呼び出しが `BadUserAccessDenied`（ドライバ書き込み 0 回）。
  - 匿名ロール `Read,Write,Call` → `Write` が Good（ドライバ書き込み 1 回、過剰拒否なし）。
  - 匿名ロール `Read,Write,Call` → `Method` 呼び出しが Good（方式 A、ドライバ書き込み 1 回）。

## 逸脱（DESIGN.md との差分）

- **bcrypt → PBKDF2**（§9.2 は bcrypt を例示）: 追加依存を避け `System.Security.Cryptography` の
  `Rfc2898DeriveBytes.Pbkdf2` を採用。自己記述形式でアルゴリズム/反復回数を保持するため将来のアルゴリズム
  移行も可能。OWASP 推奨の反復回数（SHA256 で 210,000）を満たす。
- **`ClaimsPrincipal` → `string` userId**: OPC UA のユーザー識別は `IIdentity`（UserName / Certificate /
  Anonymous）で、ノードマネージャーの `ISystemContext.UserId` は文字列。Web 側（#55/#56）で
  `ClaimsPrincipal` を扱う場合、`Name` を userId として渡す薄い変換層を想定。

## 残課題（本 Issue の完了条件外 / 将来 Issue）

- **Web / gRPC 経路の認可**: 本実装の権限ゲートは OPC UA ノードマネージャー（Write/Call）のみ。
  gRPC `UaetherBackend` と Web UI の書き込み経路はノードマネージャーを通らないため、
  ASP.NET Core の認証・認可（#55 認証 / #56 認可・ロール）で別途ゲートする必要がある。
- **UserName UserTokenPolicy + `IUserAuthenticator`**: OPC UA セッション確立時のユーザー名/パスワード認証
  （`PasswordHash` を `IPasswordHasher.Verify` で検証）は未配線。現状は匿名セッションのみで、
  匿名ロールの権限でゲートされる。
- **証明書検証の厳格化**（§9.5）: 鍵長 2048bit 以上・有効期限・CN 一致の強制、CRL / OCSP 照会、
  `FileCertificateTrustStore` を SDK の `CertificateValidation` に接続する配線は未実施
  （現状はテストホストで `AutoAcceptUntrustedCertificates`）。
- **鍵ローテーション / TPM / HSM**（§9.4）: AES 鍵のローテーション機構、TPM/HSM への鍵保管は残課題。
- **ロールの階層 ID 判定**（`operator.line01.start` のような部分一致）: 現状は `PermissionType` の集合判定。
  階層 ID のワイルドカード照合は将来の拡張。
