#!/usr/bin/env bash
set -euo pipefail
SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPO_ROOT="$(cd "$SCRIPT_DIR/.." && pwd)"
OUTPUT="${1:-$REPO_ROOT/publish/framework-dependent}"
cd "$REPO_ROOT/src/NginxManager.Web"
npm ci
npm run build
dotnet publish "$REPO_ROOT/src/NginxManager.Api/NginxManager.Api.csproj" -c Release --self-contained false -p:UseAppHost=false -o "$OUTPUT"
cp "$REPO_ROOT/README.md" "$OUTPUT/"
echo "Build complete: $OUTPUT"
