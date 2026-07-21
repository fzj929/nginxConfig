#!/usr/bin/env bash
set -euo pipefail
systemctl start nginx-manager.service
systemctl --no-pager status nginx-manager.service

