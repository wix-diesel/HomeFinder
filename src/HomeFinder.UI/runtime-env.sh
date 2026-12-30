#!/bin/sh
set -eu
cat > /usr/share/nginx/html/env.js <<EOF
window.__APP_CONFIG__ = {
  VITE_API_BASE_URL: "${VITE_API_BASE_URL:-http://localhost:5000}",
  VITE_AZURE_CLIENT_ID: "${VITE_AZURE_CLIENT_ID:-}",
  VITE_AZURE_TENANT_ID: "${VITE_AZURE_TENANT_ID:-}",
  VITE_AZURE_REDIRECT_URI: "${VITE_AZURE_REDIRECT_URI:-}",
  VITE_AZURE_SCOPES: "${VITE_AZURE_SCOPES:-openid,profile,email}",
  VITE_AZURE_API_SCOPE: "${VITE_AZURE_API_SCOPE:-}",
};
EOF

# API のパスや nginx の設定文字をポリシーへ埋め込まない。
api_url=${VITE_API_BASE_URL:-http://localhost:5000}
case "$api_url" in
  http://*|https://*)
    authority=${api_url#*://}
    authority=${authority%%/*}
    case "$authority" in
      ''|*[!a-zA-Z0-9.:-]*) echo "VITE_API_BASE_URL のホスト名またはポートが不正です。" >&2; exit 1 ;;
    esac
    api_origin="${api_url%%:*}://$authority"
    ;;
  //*) echo "VITE_API_BASE_URL のスキームを指定してください。" >&2; exit 1 ;;
  /*) api_origin='' ;;
  *) echo "VITE_API_BASE_URL は HTTP(S) URL または / から始まるパスで指定してください。" >&2; exit 1 ;;
esac

case "${HOMEFINDER_CSP_MODE:-report-only}" in
  enforce) header=Content-Security-Policy ;;
  report-only) header=Content-Security-Policy-Report-Only ;;
  *) echo "HOMEFINDER_CSP_MODE は enforce または report-only で指定してください。" >&2; exit 1 ;;
esac

# MSAL のサイレント認証では同一オリジンのコールバックも iframe で表示する。
cat > /tmp/homefinder-csp.conf <<EOF || exit 1
add_header $header "default-src 'self'; base-uri 'self'; object-src 'none'; \
script-src 'self'; style-src 'self' 'unsafe-inline' https://fonts.googleapis.com; \
font-src 'self' https://fonts.gstatic.com; img-src 'self' data: blob: $api_origin; \
connect-src 'self' $api_origin https://login.microsoftonline.com https://fonts.googleapis.com https://fonts.gstatic.com; \
frame-ancestors 'self'; frame-src 'self' https://login.microsoftonline.com; \
form-action 'self' https://login.microsoftonline.com" always;
EOF
exec nginx -g 'daemon off;'
