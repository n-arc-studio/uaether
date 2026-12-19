# タスク D5: gRPC API

状態: ⏳ 未着手（コード生成設定は完了、2026-12-20）

## 済み

`src/Uaether.Host/Uaether.Host.csproj` に以下を設定済み。

- `Grpc.AspNetCore` 2.85.0 / `Grpc.Tools` 2.86.0
- `<Protobuf Include="..\..\uaether\api.proto" ProtoRoot="..\..\uaether" GrpcServices="Server" Access="Public" />`
- 生成結果: `obj/Debug/net9.0/Api.cs` / `ApiGrpc.cs`（csharp_namespace `Uaether.Api.V1`）

## 実施内容

`uaether/api.proto` のサービスを実装（優先順）:

1. `AddressSpaceService`
2. `TelemetryService`
3. `DeviceService`
4. `DiagnosticsService`
5. `MethodService` / `FleetService`（Phase 1 後半）

## 関連

- Property 書き込みは gRPC/API 経由のみ（→ [B-design-decisions.md](B-design-decisions.md)）
