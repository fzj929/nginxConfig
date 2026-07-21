#!/usr/bin/env bash
set -euo pipefail
if [[ $EUID -ne 0 ]]; then echo "Run as root." >&2; exit 1; fi
SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
PACKAGE_DIR="${1:?Usage: deploy-linux.sh PACKAGE_DIR [INSTALL_DIR]}"
INSTALL_DIR="${2:-/opt/nginx-manager}"
SERVICE_USER="${NGINX_MANAGER_USER:-nginx-manager}"
[[ -f "$PACKAGE_DIR/NginxManager.Api.dll" ]] || { echo "Package directory does not contain NginxManager.Api.dll" >&2; exit 1; }
command -v dotnet >/dev/null 2>&1 || { echo "dotnet not found. Install ASP.NET Core 8 Runtime first." >&2; exit 1; }
dotnet --list-runtimes | grep -q '^Microsoft\.AspNetCore\.App 8\.' || { echo "Microsoft.AspNetCore.App 8.x was not found. Install ASP.NET Core 8 Runtime first." >&2; exit 1; }
DOTNET_HOST="$(command -v dotnet)"
id "$SERVICE_USER" >/dev/null 2>&1 || useradd --system --home "$INSTALL_DIR" --shell /usr/sbin/nologin "$SERVICE_USER"
install -d -o "$SERVICE_USER" -g "$SERVICE_USER" "$INSTALL_DIR" "$INSTALL_DIR/data"
find "$PACKAGE_DIR" -mindepth 1 -maxdepth 1 ! -name data ! -name appsettings.Production.json -exec cp -a {} "$INSTALL_DIR/" \;
chown -R "$SERVICE_USER:$SERVICE_USER" "$INSTALL_DIR"
install -m 0644 "$SCRIPT_DIR/nginx-manager.service" /etc/systemd/system/nginx-manager.service
sed -i "s|/usr/bin/dotnet|$DOTNET_HOST|; s|/opt/nginx-manager|$INSTALL_DIR|g" /etc/systemd/system/nginx-manager.service
systemctl daemon-reload
systemctl enable --now nginx-manager.service
systemctl --no-pager status nginx-manager.service
