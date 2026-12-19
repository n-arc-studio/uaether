# タスク D3: Virtual ドライバ

状態: ✅ 完了（2026-12-20）

## 内容

`src/Uaether.Drivers.Virtual`

- `Waveform` — 波形種別（Sine / Triangle / Square / Sawtooth / Random など）
- `VirtualDriver` — `PeriodicTimer` ループで波形を生成し、変化検知で購読へ配信。
  `SetWaveform` / `SetValue` で手動設定も可能
- `VirtualDriverFactory` / `VirtualDriverLog`

## テスト

`tests/Uaether.Drivers.Tests/VirtualDriverTests.cs`

## 残作業

なし
