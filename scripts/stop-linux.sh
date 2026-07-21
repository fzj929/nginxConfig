#!/usr/bin/env bash
set -euo pipefail
systemctl stop nginx-manager.service
systemctl --no-pager status nginx-manager.service || true

