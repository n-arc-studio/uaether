# uaether Docker イメージ（→ docs/RELEASE.md）
#
# ビルド（コンテキストはリポジトリルート）:
#   docker build -f packaging/docker/Dockerfile -t ghcr.io/n-arc-studio/uaether:0.2.0 .
#
# 起動:
#   docker run -d --name uaether -p 5000:5000 -p 4840:4840 -v uaether-data:/app/data \
#     ghcr.io/n-arc-studio/uaether:0.2.0
#   Web UI  http://localhost:5000
#   OPC UA  opc.tcp://localhost:4840/uaether

# ---------- build ----------
FROM mcr.microsoft.com/dotnet/sdk:10.0-noble AS build
ARG VERSION=0.0.0-dev
WORKDIR /src

# 復元だけ先に行い、ソース変更時のキャッシュを効かせる
COPY Directory.Build.props ./
COPY uaether/ uaether/
COPY schemas/ schemas/
COPY src/ src/

RUN --mount=type=cache,target=/root/.nuget/packages \
    dotnet publish src/Uaether.Host/Uaether.Host.csproj -c Release -o /out \
      -p:Version=${VERSION} -p:UseAppHost=true --nologo

# ---------- runtime ----------
FROM mcr.microsoft.com/dotnet/aspnet:10.0-noble AS runtime

# ICU は aspnet イメージに同梱済み（InvariantGlobalization=false のため必須、→ DESIGN.md §12.7）
# Uaether__DataRoot にデータを集約する（監査ログ / 秘密情報 / NodeId マップ / PKI / データ保護キー）
ENV ASPNETCORE_URLS=http://0.0.0.0:5000 \
    DOTNET_EnableDiagnostics=0 \
    Uaether__Server__BaseAddresses__0=opc.tcp://0.0.0.0:4840/uaether \
    Uaether__DataRoot=/app/data

# healthcheck 用の curl（イメージサイズを抑えるため recommends なし）
RUN apt-get update \
    && apt-get install -y --no-install-recommends curl ca-certificates \
    && rm -rf /var/lib/apt/lists/*

WORKDIR /app
COPY --from=build /out ./
COPY LICENSE THIRD-PARTY-NOTICES.md ./

# 非 root（app ユーザー）で実行。data はボリューム or バインドマウントで永続化する
RUN mkdir -p /app/data && chown -R app:app /app
USER app
VOLUME ["/app/data"]

EXPOSE 5000 4840

HEALTHCHECK --interval=30s --timeout=5s --start-period=25s --retries=3 \
    CMD curl -fsS http://127.0.0.1:5000/healthz || exit 1

ENTRYPOINT ["/app/Uaether.Host"]
