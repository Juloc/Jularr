#!/usr/bin/env bash
# The made-up books of the local preview (scripts/web-preview.sh): soft tones, invented titles and people, small files. Needs ffmpeg on the PATH
# (scripts/local-ffmpeg.sh) and python3. What is there stays.
#   scripts/web-preview-media.sh <book library folder>
set -euo pipefail
library="${1:?book library folder}"
work="$(mktemp -d)"
trap 'rm -rf "${work}"' EXIT
run() { ffmpeg -hide_banner -loglevel error -y "$@"; }
picture() { run -f lavfi -i "color=c=$1:s=600x600,drawbox=x=60:y=60:w=480:h=480:color=$2:t=24" -frames:v 1 "$3"; }

# One M4B with eight chapters of five minutes, tags and an embedded cover; the second reader makes a second edition of the same book.
m4b() {
  local file="$1" narrator="$2" tone="$3" colour="$4" chapter
  [[ -f "${file}" ]] && return
  mkdir -p "$(dirname "${file}")"
  { echo ";FFMETADATA1"
    for chapter in 1 2 3 4 5 6 7 8; do
      printf '[CHAPTER]\nTIMEBASE=1/1000\nSTART=%d\nEND=%d\ntitle=Chapter %d\n' $(((chapter - 1) * 300000)) $((chapter * 300000)) "${chapter}"
    done; } >"${work}/chapters.txt"
  picture "${colour}" white "${work}/cover.jpg"
  run -f lavfi -i "sine=frequency=${tone}:sample_rate=22050:duration=2400" -i "${work}/chapters.txt" -i "${work}/cover.jpg" \
    -map 0:a -map 2:v -map_metadata 1 -map_chapters 1 -filter:a volume=0.15 -c:a aac -b:a 24k -ac 1 -c:v mjpeg -disposition:v attached_pic \
    -metadata title="The Vellmar Lantern" -metadata album="The Vellmar Lantern" -metadata artist="Mara Quillfen" -metadata album_artist="Mara Quillfen" \
    -metadata composer="${narrator}" -metadata date=2020 -metadata:s:a:0 language=eng -movflags +faststart -f mp4 "${file}.partial"
  mv "${file}.partial" "${file}"
}

m4b "${library}/The Vellmar Lantern/The Vellmar Lantern.m4b" "Nela Torvin" 220 0x24406b
m4b "${library}/The Vellmar Lantern (read by Arroway)/The Vellmar Lantern.m4b" "Pim Arroway" 262 0x6b3a24

# Five MP3 parts of four minutes with track numbers, and a cover.jpg beside them.
folder="${library}/Salt Signals of Orrin"
mkdir -p "${folder}"
for part in 1 2 3 4 5; do
  file="${folder}/0${part} Part ${part}.mp3"
  [[ -f "${file}" ]] && continue
  run -f lavfi -i "sine=frequency=$((180 + part * 25)):sample_rate=22050:duration=240" -filter:a volume=0.15 -c:a libmp3lame -b:a 32k -ac 1 -id3v2_version 4 \
    -metadata title="Part ${part}" -metadata album="Salt Signals of Orrin" -metadata artist="Jonas Ferrowby" -metadata album_artist="Jonas Ferrowby" \
    -metadata track="${part}/5" -metadata NARRATOR="Sanne Obrecht" -metadata TLAN=eng -f mp3 "${file}.partial"
  mv "${file}.partial" "${file}"
done
[[ -f "${folder}/cover.jpg" ]] || picture 0x1f5c4a white "${folder}/cover.jpg"

# A book without audio: a small EPUB.
book="${library}/The Quendle Orchard/The Quendle Orchard.epub"
if [[ ! -f "${book}" ]]; then
  mkdir -p "$(dirname "${book}")"
  python3 - "${book}" <<'PY'
import sys, zipfile
with zipfile.ZipFile(sys.argv[1], "w") as epub:
    epub.writestr("mimetype", "application/epub+zip", compress_type=zipfile.ZIP_STORED)
    epub.writestr("META-INF/container.xml", '<?xml version="1.0"?><container version="1.0" xmlns="urn:oasis:names:tc:opendocument:xmlns:container"><rootfiles><rootfile full-path="content.opf" media-type="application/oebps-package+xml"/></rootfiles></container>')
    epub.writestr("content.opf", '<?xml version="1.0"?><package xmlns="http://www.idpf.org/2007/opf" version="3.0" unique-identifier="id"><metadata xmlns:dc="http://purl.org/dc/elements/1.1/"><dc:identifier id="id">preview-orchard</dc:identifier><dc:title>The Quendle Orchard</dc:title><dc:creator>Ida Braskell</dc:creator><dc:language>en</dc:language></metadata><manifest><item id="one" href="one.xhtml" media-type="application/xhtml+xml"/></manifest><spine><itemref idref="one"/></spine></package>')
    epub.writestr("one.xhtml", '<?xml version="1.0"?><html xmlns="http://www.w3.org/1999/xhtml"><head><title>One</title></head><body><p>A made-up page.</p></body></html>')
PY
fi
