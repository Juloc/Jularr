# Jularr: the web host with every tool its features use; all state under /data, libraries under /media.

FROM node:26-bookworm-slim AS frontend
WORKDIR /src/src/Jularr.Frontend
COPY src/Jularr.Frontend/package.json src/Jularr.Frontend/package-lock.json ./
RUN npm ci --no-audit --no-fund
COPY src/Jularr.Frontend/ ./
RUN npm run build

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
ARG TARGETARCH
WORKDIR /src
# Project manifests change less often than source. Restore stays cached between code-only builds.
COPY src/Jularr.Integrations/Jularr.Integrations.csproj src/Jularr.Integrations/
COPY src/Jularr.Backend/Jularr.Backend.csproj src/Jularr.Backend/
COPY src/Jularr.Workers/Jularr.Workers.csproj src/Jularr.Workers/
COPY src/Jularr.Frontend/Jularr.Frontend.csproj src/Jularr.Frontend/
COPY src/Jularr.Web/Jularr.Web.csproj src/Jularr.Web/
# The copy of the base that the pages of src/Jularr.Web run on, and the files its projects take their settings from.
COPY Directory.Build.props Directory.Packages.props ./
COPY base/build/ base/build/
COPY base/src/Base.Accounts/Base.Accounts.csproj base/src/Base.Accounts/
COPY base/src/Base.Core/Base.Core.csproj base/src/Base.Core/
COPY base/src/Base.Data/Base.Data.csproj base/src/Base.Data/
COPY base/src/Base.Service/Base.Service.csproj base/src/Base.Service/
COPY base/src/Base.Ui/Base.Ui.csproj base/src/Base.Ui/
COPY base/src/Base.Web/Base.Web.csproj base/src/Base.Web/
# Native libraries only for the image's own platform, not for every system ONNX Runtime and SkiaSharp support.
RUN --mount=type=cache,target=/root/.nuget/packages \
    dotnet restore src/Jularr.Frontend/Jularr.Frontend.csproj \
      --runtime linux-$([ "$TARGETARCH" = "arm64" ] && echo arm64 || echo x64)

COPY . .
COPY --from=frontend /src/src/Jularr.Frontend/wwwroot/ src/Jularr.Frontend/wwwroot/
COPY --from=frontend /src/src/Jularr.Frontend/Assets/Generated/ src/Jularr.Frontend/Assets/Generated/
# The release workflow passes the tag's version; the Admin System page shows it.
ARG JULARR_VERSION=0.0.0-dev
RUN --mount=type=cache,target=/root/.nuget/packages \
    dotnet publish src/Jularr.Frontend/Jularr.Frontend.csproj \
      --configuration Release --output /app -p:Version=$JULARR_VERSION \
      --runtime linux-$([ "$TARGETARCH" = "arm64" ] && echo arm64 || echo x64) --self-contained false

# The base image with every tool, without the app: image.yml keeps its layers in the GitHub cache on main for the release.
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime-base
ARG TARGETARCH
ARG FPCALC_VERSION=1.6.2
ARG FPCALC_SHA256_AMD64=c968ad4a0821592a79b158fb2e1f46cbe0a22a0a1dbc0743c67d68e75d15d2bb
ARG FPCALC_SHA256_ARM64=3aa1498126ed272d805bc9d081c77965c9e1e1a0891bb112c13b56ef2ad47bad
ARG SEVENZIP_VERSION=26.07
ARG SEVENZIP_SHA256_AMD64=727abe35ce156da6eb45c369467e2d10ca22939b647fe5c011745d9556a55615
ARG SEVENZIP_SHA256_ARM64=0258c6db458e72ea7bdcf7537f5ea7a0668b6427dd87858aebec715a31d6149b
ARG WIREPROXY_VERSION=1.1.3
ARG WIREPROXY_SHA256_AMD64=e88c1d090740373fc606c1bafd81d9a5eadc642cce5667616e20e9d7a444f51c
ARG WIREPROXY_SHA256_ARM64=370e00bd2167960d1ecd1c3c1439715bbaa94a0a110a2040468670c9af6021b6
ARG CODEX_VERSION=0.166.0
ARG CODEX_SHA256_AMD64=a0bf572d2f93f056c6712a6da348e96078dc84f3885fd7be67807ef389cb3978
ARG CODEX_SHA256_ARM64=94eb707605ec2646b2e05b7edf7c4e7b3ccf02b16237c34ae9beb8cfb7f810a9
# Jellyfin's FFmpeg plays and converts, with Intel, AMD and NVIDIA hardware transcoding; Chromaprint's own static fpcalc
# fingerprints music, pinned by hash; 7-Zip unpacks downloads and comics, its own release pinned by hash (the distribution's version stays behind on security fixes), par2 repairs; libjxl's cjxl encodes the cover cache as JPEG XL;
# DjVuLibre's ddjvu and djvused draw and count the pages of DjVu books for the reader (its package needs curl, which therefore stays); the PostgreSQL 18 client backs up and restores;
# wireproxy, pinned by hash, is the optional VPN module's userspace WireGuard client (no capability, no network interface);
# OpenAI's Codex CLI, pinned by hash, is the admin-only AI connection (its sign-in lives under /data/codex).
# Xvfb is the virtual display the source browser draws on, so it runs as an ordinary browser rather than headless.
# tini is PID 1: it hands docker stop's SIGTERM to Jularr and reaps the tools Jularr starts, also without init: true in compose.
RUN set -eux;     apt-get update;     apt-get install -y --no-install-recommends ca-certificates curl tini;     codename="$(. /etc/os-release && echo "$VERSION_CODENAME")";     curl -fsSL https://repo.jellyfin.org/jellyfin_team.gpg.key -o /usr/share/keyrings/jellyfin.asc;     echo "deb [signed-by=/usr/share/keyrings/jellyfin.asc] https://repo.jellyfin.org/ubuntu $codename main" > /etc/apt/sources.list.d/jellyfin.list;     install -d /usr/share/postgresql-common/pgdg;     curl -fsSL https://www.postgresql.org/media/keys/ACCC4CF8.asc -o /usr/share/postgresql-common/pgdg/apt.postgresql.org.asc;     echo "deb [signed-by=/usr/share/postgresql-common/pgdg/apt.postgresql.org.asc] https://apt.postgresql.org/pub/repos/apt $codename-pgdg main" > /etc/apt/sources.list.d/pgdg.list;     apt-get update;     apt-get install -y --no-install-recommends jellyfin-ffmpeg7 par2 xz-utils libjxl-tools djvulibre-bin postgresql-client-18;     browser_packages="";     for pkg in libasound2t64 libasound2 libatk-bridge2.0-0 libatk1.0-0 libatk-bridge2.0-0t64 libatk1.0-0t64 libatspi2.0-0t64 libatspi2.0-0 libcups2t64 libcups2 libdbus-1-3 libnss3 libnspr4 libgbm1 libdrm2 libglib2.0-0 libx11-6 libxcb1 libxcomposite1 libxdamage1 libxext6 libxfixes3 libxkbcommon0 libxrandr2 libxshmfence1 libpango-1.0-0 libcairo2 libx11-xcb1 libxrender1 libxss1 libxi6 libxtst6 fonts-liberation; do if apt-cache policy "$pkg" | grep -Eq "Candidate: [0-9]"; then browser_packages="$browser_packages $pkg"; fi; done;     apt-get install -y --no-install-recommends xvfb $browser_packages; install -d -m 1777 /tmp/.X11-unix;     ln -s /usr/lib/jellyfin-ffmpeg/ffmpeg /usr/local/bin/ffmpeg;     ln -s /usr/lib/jellyfin-ffmpeg/ffprobe /usr/local/bin/ffprobe;     case "${TARGETARCH:-amd64}" in         arm64) fpcalc_arch=arm64; fpcalc_sha256="$FPCALC_SHA256_ARM64" ;;         *) fpcalc_arch=x86_64; fpcalc_sha256="$FPCALC_SHA256_AMD64" ;;     esac;     curl -fsSL "https://github.com/acoustid/chromaprint/releases/download/v$FPCALC_VERSION/chromaprint-fpcalc-$FPCALC_VERSION-linux-$fpcalc_arch.tar.gz" -o /tmp/fpcalc.tar.gz;     echo "$fpcalc_sha256  /tmp/fpcalc.tar.gz" | sha256sum -c -;     tar -xzf /tmp/fpcalc.tar.gz -C /tmp;     install -m 0755 "/tmp/chromaprint-fpcalc-$FPCALC_VERSION-linux-$fpcalc_arch/fpcalc" /usr/local/bin/fpcalc;     rm -rf /tmp/fpcalc.tar.gz /tmp/chromaprint-fpcalc-*;     case "${TARGETARCH:-amd64}" in         arm64) sevenzip_arch=arm64; sevenzip_sha256="$SEVENZIP_SHA256_ARM64" ;;         *) sevenzip_arch=x64; sevenzip_sha256="$SEVENZIP_SHA256_AMD64" ;;     esac;     curl -fsSL "https://github.com/ip7z/7zip/releases/download/$SEVENZIP_VERSION/7z$(echo "$SEVENZIP_VERSION" | tr -d .)-linux-$sevenzip_arch.tar.xz" -o /tmp/7zip.tar.xz;     echo "$sevenzip_sha256  /tmp/7zip.tar.xz" | sha256sum -c -;     install -d /tmp/7zip /usr/share/doc/7zip;     tar -xJf /tmp/7zip.tar.xz -C /tmp/7zip;     install -m 0755 /tmp/7zip/7zz /usr/local/bin/7zz;     install -m 0644 /tmp/7zip/License.txt /usr/share/doc/7zip/License.txt;     rm -rf /tmp/7zip.tar.xz /tmp/7zip;     case "${TARGETARCH:-amd64}" in         arm64) wireproxy_arch=arm64; wireproxy_sha256="$WIREPROXY_SHA256_ARM64" ;;         *) wireproxy_arch=amd64; wireproxy_sha256="$WIREPROXY_SHA256_AMD64" ;;     esac;     curl -fsSL "https://github.com/pufferffish/wireproxy/releases/download/v$WIREPROXY_VERSION/wireproxy_linux_$wireproxy_arch.tar.gz" -o /tmp/wireproxy.tar.gz;     echo "$wireproxy_sha256  /tmp/wireproxy.tar.gz" | sha256sum -c -;     tar -xzf /tmp/wireproxy.tar.gz -C /tmp wireproxy;     install -m 0755 /tmp/wireproxy /usr/local/bin/wireproxy;     rm -f /tmp/wireproxy.tar.gz /tmp/wireproxy;     case "${TARGETARCH:-amd64}" in         arm64) codex_arch=aarch64; codex_sha256="$CODEX_SHA256_ARM64" ;;         *) codex_arch=x86_64; codex_sha256="$CODEX_SHA256_AMD64" ;;     esac;     curl -fsSL "https://github.com/openai/codex/releases/download/rust-v$CODEX_VERSION/codex-$codex_arch-unknown-linux-musl.tar.gz" -o /tmp/codex.tar.gz;     echo "$codex_sha256  /tmp/codex.tar.gz" | sha256sum -c -;     tar -xzf /tmp/codex.tar.gz -C /tmp;     install -m 0755 "/tmp/codex-$codex_arch-unknown-linux-musl" /usr/local/bin/codex;     rm -f /tmp/codex.tar.gz "/tmp/codex-$codex_arch-unknown-linux-musl";     apt-get autoremove -y;     rm -rf /var/lib/apt/lists/*;     ffmpeg -version > /dev/null; ffprobe -version > /dev/null; fpcalc -version > /dev/null; 7zz i | grep -qF "7-Zip (z) $SEVENZIP_VERSION"; par2 -V > /dev/null; cjxl --version > /dev/null; command -v ddjvu > /dev/null; command -v djvused > /dev/null; command -v Xvfb > /dev/null; tini --version > /dev/null; wireproxy -v > /dev/null; codex --version > /dev/null; pg_dump --version;     mkdir -p /data /media;     chown app:app /data

FROM runtime-base AS runtime
WORKDIR /app
COPY --from=build /app ./
# The browser for sources that put a browser check in front of their pages is added later, not in the image.
COPY --from=build /src/deploy/browser/browser.sh /usr/local/bin/jularr-browser
RUN chmod +x /usr/local/bin/jularr-browser
ENV DataPath=/data \
    Storage__LocalPaths__0=/media \
    ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080
USER app
# Healthy once the application serves with a current database; the start period covers the backup and the migrations of an update.
HEALTHCHECK --interval=15s --timeout=5s --start-period=10m --retries=3 \
    CMD curl --fail --silent --output /dev/null --max-time 4 "http://127.0.0.1:${ASPNETCORE_HTTP_PORTS:-8080}/health/ready" || exit 1
ENTRYPOINT ["tini", "--", "dotnet", "Jularr.Frontend.dll"]
