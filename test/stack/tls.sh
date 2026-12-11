#!/usr/bin/env bash
# Test-only TLS: a throwaway CA and a certificate for the catcher, so the plugin's HTTPS-only webhook can be
# tested against it. Only the TEST Jellyfin trusts this CA (mounted via SSL_CERT_DIR). The CA key stays in
# data/tls/private and is never mounted into a container.
set -euo pipefail
cd "$(dirname "$0")"
D=data/tls
mkdir -p "$D/ca" "$D/private" "$D/catcher"
if [ ! -f "$D/ca/jdp-test-ca.pem" ]; then
  openssl req -x509 -newkey rsa:2048 -nodes -days 3650 -subj "/CN=JDP test CA" \
    -keyout "$D/private/ca.key" -out "$D/ca/jdp-test-ca.pem" 2>/dev/null
fi
if [ ! -f "$D/catcher/cert.pem" ]; then
  openssl req -newkey rsa:2048 -nodes -subj "/CN=catcher" -keyout "$D/catcher/key.pem" -out "$D/private/catcher.csr" 2>/dev/null
  printf 'subjectAltName=DNS:catcher\nextendedKeyUsage=serverAuth\n' > "$D/private/ext.cnf"
  openssl x509 -req -in "$D/private/catcher.csr" -CA "$D/ca/jdp-test-ca.pem" -CAkey "$D/private/ca.key" -CAcreateserial \
    -days 3650 -extfile "$D/private/ext.cnf" -out "$D/catcher/cert.pem" 2>/dev/null
fi
echo "test TLS ready in $D"
