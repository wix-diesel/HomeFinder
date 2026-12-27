#!/bin/sh
# ビルド済みの UI イメージを外部ネットワークに接続せず検査する。
set -eu
image=${1:-homefinder-ui:ci}

check_headers() {
  mode=$1
  expected=$2
  container=$(docker run -d --network none \
    -e HOMEFINDER_CSP_MODE="$mode" -e VITE_API_BASE_URL=https://api.example.test:8443/v1 \
    "$image")
  trap 'docker rm -f "$container" >/dev/null' EXIT
  for path in / /login /auth-popup.html /env.js; do
    raw_headers=$(docker exec "$container" curl -fsS --retry 5 --retry-connrefused -I "http://127.0.0.1$path")
    headers=$(printf '%s\n' "$raw_headers" | tr -d '\r')
    printf '%s\n' "$headers" | grep -Eq '^HTTP/[^ ]+ 200( |$)'
    printf '%s\n' "$headers" | grep -Fxiq 'X-Content-Type-Options: nosniff'
    printf '%s\n' "$headers" | grep -Fxiq 'Referrer-Policy: strict-origin-when-cross-origin'
    test "$(printf '%s\n' "$headers" | grep -ic '^Content-Security-Policy')" = 1
    policy=$(printf '%s\n' "$headers" | grep -i "^$expected:")
    printf '%s\n' "$policy" | grep -Fq "script-src 'self';"
    printf '%s\n' "$policy" | grep -Fq "frame-ancestors 'self';"
    printf '%s\n' "$policy" | grep -Fq "connect-src 'self' https://api.example.test:8443 https://login.microsoftonline.com"
  done
  docker rm -f "$container" >/dev/null
  trap - EXIT
  echo "$expected の確認に成功しました。"
}

# 初期状態では有効な認証フローを止めないように監視だけ行う。
check_headers "" Content-Security-Policy-Report-Only
check_headers enforce Content-Security-Policy
