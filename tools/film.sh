#!/usr/bin/env bash
# Turns the step films of a self-test run (-peakxr-film, docs/testing.md) into mp4s small enough for a GitHub issue.
#   tools/film.sh [--plain] RUN...
# RUN is a rig run folder (its shots/ holds the films) or a PeakXR-selftest folder. Each film-<step>-<view>/ becomes
# film-<step>-<view>.mp4 beside it: H.264, yuv420p, +faststart, 30 fps, at most 960 px wide, under 10 MB. Every frame
# lasts until the next one's capture time from index.jsonl, so the video keeps real time when the rig dropped frames.
# The step id and the elapsed time are burnt in at the top left; --plain leaves them out.
set -euo pipefail
# Dots in awk's numbers and numfmt's sizes, whatever the machine's locale.
export LC_ALL=C

LIMIT=$((10 * 1000 * 1000))
# Bitrate budget: 90 % of the limit over the film's length, so one pass lands under it.
BUDGET=$((9 * 1000 * 1000))

die() { printf 'film: %s\n' "$*" >&2; exit 1; }
command -v ffmpeg >/dev/null || die "ffmpeg not found"
command -v jq >/dev/null || die "jq not found"

text=1
[[ ${1:-} == --plain ]] && { text=0; shift; }
(($# > 0)) || die "usage: tools/film.sh [--plain] RUN..."

tmp=$(mktemp -d)
trap 'rm -rf "$tmp"' EXIT

encode() { # DIR OUT
    local dir=$1 out=$2 list=$tmp/list.ffconcat step seconds rate width crf vf
    # Written frames by number; a frame whose file is gone is left out, so its time goes to the one before.
    jq -r 'select(.file != null) | [.n, .file, .t] | @tsv' "$dir/index.jsonl" | sort -n |
        while IFS=$'\t' read -r _ file t; do
            [[ -f $dir/$file ]] && printf '%s\t%s\n' "$file" "$t"
        done >"$tmp/frames.tsv"
    [[ -s $tmp/frames.tsv ]] || { echo "film: $dir has no frames, skipped" >&2; return 0; }
    # The last frame lasts the film's mean interval; the concat demuxer ignores the last entry's duration, so the
    # last file is listed twice.
    awk -F'\t' -v dir="$dir" '
        { f[NR] = $1; t[NR] = $2 }
        END {
            last = NR > 1 ? (t[NR] - t[1]) / (NR - 1) : 1 / 15
            print "ffconcat version 1.0"
            for (i = 1; i <= NR; i++) {
                d = i < NR ? t[i + 1] - t[i] : last
                gsub(/\047/, "\047\\\047\047", f[i])
                printf "file \047%s/%s\047\nduration %.4f\n", dir, f[i], d
            }
            printf "file \047%s/%s\047\n", dir, f[NR]
            printf "%.3f\n", t[NR] - t[1] + last > "/dev/stderr"
        }' "$tmp/frames.tsv" >"$list" 2>"$tmp/seconds"
    seconds=$(<"$tmp/seconds")
    step=$(jq -rn 'first(inputs | select(.step != null) | .step) // "film"' "$dir/index.jsonl")
    # bits/s that fit the budget, at most 4 Mb/s
    rate=$(awk -v b="$BUDGET" -v s="$seconds" 'BEGIN { r = b * 8 / (s > 1 ? s : 1); print int(r < 4e6 ? r : 4e6) }')
    width=960 crf=26
    for _ in 1 2 3; do
        vf="fps=30,scale='min($width,iw)':-2:flags=lanczos:out_range=tv,format=yuv420p"
        ((text)) && vf+=",drawtext=font=monospace:fontsize=22:fontcolor=white:box=1:boxcolor=black@0.55:boxborderw=6:x=10:y=10:text='${step//[:\'\\]/_}  %{pts\\:hms}'"
        ffmpeg -nostdin -hide_banner -loglevel error -y -f concat -safe 0 -i "$list" -vf "$vf" \
            -c:v libx264 -preset slow -crf "$crf" -maxrate "$rate" -bufsize "$((rate * 2))" \
            -pix_fmt yuv420p -color_range tv -movflags +faststart -an "$out"
        (($(stat -c %s "$out") < LIMIT)) && break
        width=$((width * 2 / 3)) crf=$((crf + 4))
    done
    local size
    size=$(stat -c %s "$out")
    ((size < LIMIT)) || { echo "film: $out is still $size bytes after three tries" >&2; status=1; }
    printf '%s\t%s s\t%s\n' "$out" "$seconds" "$(numfmt --to=iec --suffix=B "$size")"
}

found=0 status=0
for run in "$@"; do
    [[ -d $run ]] || die "$run is not a folder"
    for dir in "$run"/shots/film-*/ "$run"/film-*/; do
        [[ -f $dir/index.jsonl ]] || continue
        dir=${dir%/}
        encode "$dir" "$dir.mp4"
        found=$((found + 1))
    done
done
((found > 0)) || die "no film-*/ folder with an index.jsonl under $*"
exit "$status"
