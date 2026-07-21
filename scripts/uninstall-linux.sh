#!/usr/bin/env bash
set -euo pipefail
if [[ $EUID -ne 0 ]]; then echo "Run as root." >&2; exit 1; fi
systemctl disable --now nginx-manager.service 2>/dev/null || true
rm -f /etc/systemd/system/nginx-manager.service
systemctl daemon-reload
echo "Service removed. /opt/nginx-manager is preserved; remove it manually after backing up data and certificates."

