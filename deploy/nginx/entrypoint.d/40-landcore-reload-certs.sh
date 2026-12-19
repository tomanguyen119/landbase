#!/bin/sh
# Renewed certificates (certbot service, or files replaced in ./certs) are picked up without downtime: graceful reload every 6 hours.
set -eu
( while sleep "${CERT_RELOAD_SECONDS:-21600}"; do nginx -s reload >/dev/null 2>&1 || true; done ) &
