# Lightcone Server companion image. Build from the repository root:
#   docker build -f server/Dockerfile -t lightcone-server .
# It runs next to a headless Jellyfin; server/deploy/compose.yml puts the two together.

FROM --platform=$BUILDPLATFORM node:22-bookworm-slim AS app
WORKDIR /src/server/app
COPY server/app/package.json server/app/package-lock.json ./
RUN npm ci --no-audit --no-fund
COPY server/app/ ./
RUN npm run build

FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:8.0 AS server
ARG VERSION=0.1.0
ARG TARGETARCH
WORKDIR /src
COPY src/Lightcone.Core/ src/Lightcone.Core/
COPY src/Lightcone.Playback/ src/Lightcone.Playback/
COPY src/Lightcone.Host/ src/Lightcone.Host/
COPY server/server/ server/server/
COPY Directory.Build.props* CHANGELOG.md ./
# Cross-compiled on the build machine (fast arm64 images without emulation).
RUN arch=$([ "$TARGETARCH" = arm64 ] && echo arm64 || echo x64) \
 && dotnet publish server/server/Lightcone.Server.csproj -c Release -r linux-$arch --self-contained false -o /out -p:Version=${VERSION}

FROM mcr.microsoft.com/dotnet/aspnet:8.0-bookworm-slim
# ffmpeg is for the browser apps (Jellyfin does the transcoding for the native app). The Intel/AMD
# VA-API drivers are there so hardware conversion works once /dev/dri is passed in. Intel's comes from
# non-free: the free build can't write H.265 on 6th to 10th generation chips, which the space saver needs.
# The font is the one the site's player draws subtitles with: shared scenes have them in the picture.
RUN sed -i 's/^Components: main$/Components: main non-free/' /etc/apt/sources.list.d/debian.sources \
 && apt-get update \
 && apt-get install -y --no-install-recommends ffmpeg ca-certificates curl fonts-liberation mesa-va-drivers \
 && if [ "$(dpkg --print-architecture)" = amd64 ]; then apt-get install -y --no-install-recommends intel-media-va-driver-non-free; fi \
 && rm -rf /var/lib/apt/lists/*
COPY --from=server /out /app
COPY --from=app /src/server/app/dist /app/wwwroot
ENV LIGHTCONE_DATA=/data \
    LIGHTCONE_PORT=8650 \
    LIGHTCONE_INSTALL=docker \
    DOTNET_CLI_TELEMETRY_OPTOUT=1
VOLUME /data
EXPOSE 8650
HEALTHCHECK --interval=30s --timeout=5s --start-period=20s CMD curl -fs http://127.0.0.1:8650/api/hello || exit 1
WORKDIR /data
ENTRYPOINT ["/app/lightcone-server"]
