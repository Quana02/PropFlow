#!/bin/bash
# Existing routes only; this is process/HTTP liveness, not DB/provider readiness.
set -euo pipefail
exec 3<>/dev/tcp/127.0.0.1/8080
printf 'GET %s HTTP/1.1\r\nHost: localhost\r\nConnection: close\r\nX-Forwarded-Proto: https\r\n\r\n' "$1" >&3
IFS= read -r status <&3
[[ "$status" == "HTTP/1.1 $2 "* || "$status" == "HTTP/1.0 $2 "* ]]
