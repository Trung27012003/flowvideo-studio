#!/usr/bin/env bash
set -euo pipefail
package_dir="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)"
for tool in ffmpeg ffprobe; do
  if ! command -v "$tool" >/dev/null 2>&1; then
    echo 'Can cai FFmpeg/ffprobe: sudo apt install ffmpeg fonts-dejavu-core'
    exit 1
  fi
done
export STUDIO_DATA="${STUDIO_DATA:-${XDG_DATA_HOME:-$HOME/.local/share}/FlowVideoStudio}"
port="${STUDIO_PORT:-5080}"
if [[ ! "$port" =~ ^[0-9]+$ ]] || ((10#$port < 1 || 10#$port > 65535)); then
  echo 'STUDIO_PORT must be between 1 and 65535.' >&2
  exit 1
fi
url="http://127.0.0.1:$port"
echo "FlowVideo Studio: $url"
echo "Du lieu: $STUDIO_DATA"
echo 'Giu terminal nay mo khi su dung. Ctrl+C de dung.'
if [[ "${FLOWVIDEO_NO_BROWSER:-0}" != '1' ]] && command -v curl >/dev/null && command -v xdg-open >/dev/null; then
  (
    for ((i=0;i<60;i++)); do
      if curl --silent --fail --max-time 1 "$url/api/health" >/dev/null; then
        xdg-open "$url" >/dev/null 2>&1 || true
        break
      fi
      sleep 1
    done
  ) &
fi
cd -- "$package_dir"
exec ./Studio.Api --urls "$url"
