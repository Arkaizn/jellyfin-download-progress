#!/usr/bin/env bash
# Build and test the plugin inside the .NET SDK container (no SDK needed on the host).
#   scripts/build.sh            web tests + bundle + build + tests
#   scripts/build.sh build      web bundle + Release publish into dist/
#   scripts/build.sh test       tests only
#   scripts/build.sh package    build, then zip the plugin for a release and add it to manifest.json
set -euo pipefail
cd "$(dirname "$0")/.."
MODE="${1:-all}"
SDK_IMAGE="mcr.microsoft.com/dotnet/sdk:10.0"

if [ -f web/package.json ] && [ "$MODE" != "test" ]; then
  (cd web && { [ -d node_modules ] || npm ci --silent; } && npm run --silent build)
fi

dotnet_run() {
  docker run --rm -u "$(id -u):$(id -g)" -e HOME=/tmp -e DOTNET_CLI_TELEMETRY_OPTOUT=1 \
    -e NUGET_PACKAGES=/nuget -v jdp-nuget:/nuget -v "$PWD":/src -w /src "$SDK_IMAGE" "$@"
}

docker volume inspect jdp-nuget >/dev/null 2>&1 || {
  docker volume create jdp-nuget >/dev/null
  docker run --rm -v jdp-nuget:/nuget alpine chown "$(id -u):$(id -g)" /nuget
}

case "$MODE" in
  all)
    (cd web && npm test --silent)
    dotnet_run dotnet build Jellyfin.Plugin.DownloadProgress.sln -c Release -nologo -v q
    dotnet_run dotnet test Jellyfin.Plugin.DownloadProgress.sln -c Release --no-build -nologo -v q ;;
  test)
    dotnet_run dotnet test Jellyfin.Plugin.DownloadProgress.sln -c Release -nologo -v q ;;
  build)
    rm -rf dist
    dotnet_run dotnet publish src/Jellyfin.Plugin.DownloadProgress/Jellyfin.Plugin.DownloadProgress.csproj \
      -c Release -o dist/plugin -nologo -v q
    echo "plugin in dist/plugin" ;;
  package)
    "$0" build
    VERSION="$(grep -oP '(?<=<Version>)[^<]+' Directory.Build.props)"
    ZIP="dist/download-progress_$VERSION.zip"
    # fixed file time so the same DLL always gives the same zip and checksum
    touch -d 2000-01-01T00:00:00Z dist/plugin/Jellyfin.Plugin.DownloadProgress.dll
    (cd dist/plugin && zip -qX "../$(basename "$ZIP")" Jellyfin.Plugin.DownloadProgress.dll)
    python3 scripts/manifest.py "$VERSION" "$ZIP"
    echo "release zip in $ZIP" ;;
  *) echo "unknown mode $MODE" >&2; exit 2 ;;
esac
