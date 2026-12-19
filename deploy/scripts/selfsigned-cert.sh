#!/usr/bin/env bash
# Temporary self-signed certificate so Nginx can start before the real one exists (first install, or a closed network / internal CA
# not yet issued). Browsers will warn: replace it with the company's certificate or Let's Encrypt (RUNBOOK §4).
#   deploy/scripts/selfsigned-cert.sh erp.example.vn [deploy/certs]
set -euo pipefail
NAME=${1:?Cách dùng: selfsigned-cert.sh <tên miền> [thư mục]}
DIR=${2:-$(dirname "$0")/../certs}
mkdir -p "$DIR" && chmod 755 "$DIR"
umask 077
openssl req -x509 -newkey rsa:2048 -nodes -days 30 -subj "/CN=$NAME" -addext "subjectAltName=DNS:$NAME" \
  -keyout "$DIR/privkey.pem" -out "$DIR/fullchain.pem" 2>/dev/null
chmod 644 "$DIR/fullchain.pem"
# Nginx runs as uid 101 and must read the key; keep it out of reach of other users on the host.
chmod 640 "$DIR/privkey.pem"; chgrp 101 "$DIR/privkey.pem" 2>/dev/null || chmod 644 "$DIR/privkey.pem"
echo "Đã tạo chứng chỉ tự ký 30 ngày cho $NAME trong $DIR"
