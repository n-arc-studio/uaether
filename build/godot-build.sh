#!/usr/bin/env bash
# Godot クライアントの Linux ビルド（→ docs/DESIGN.md §5.4.1）
#   ./build/godot-build.sh [windows|linux] [debug|release]
set -euo pipefail

TARGET="${1:-linux}"
CONFIG="${2:-release}"
GODOT="${GODOT_PATH:-godot}"
PROJECT="client/UaetherGodot/project.godot"

if ! command -v "$GODOT" >/dev/null 2>&1; then
  echo "Godot が見つかりません: $GODOT（GODOT_PATH を設定）" >&2
  exit 1
fi

if [ ! -f "$PROJECT" ]; then
  echo "Godot プロジェクトがありません: $PROJECT（Phase 2 で作成）" >&2
  exit 1
fi

case "$TARGET" in
  windows) EXPORTER=Windows ;;
  linux)   EXPORTER=Linux ;;
  *) echo "不明なターゲット: $TARGET" >&2; exit 1 ;;
esac

OUTDIR="export/$TARGET"
mkdir -p "$OUTDIR"

if [ "$CONFIG" = "release" ]; then FLAG=export-release; else FLAG=export-debug; fi

echo "Exporting $TARGET ($CONFIG) ..."
"$GODOT" --headless --path "$PROJECT" --"$FLAG" "$EXPORTER" "$OUTDIR/uaether-$TARGET"

echo "OK: $OUTDIR"
