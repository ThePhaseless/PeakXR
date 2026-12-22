#!/usr/bin/env bash
# Compare the two-client multiplayer test logs (docs/testing.md, "Two-client multiplayer test") and print one
# PASS/FAIL/SKIP/UNTESTED/N/A/INFO line per check.
#   tools/mp-check.sh [--modded-b] [mp-dir]   (default: $HOME/.var/app/com.valvesoftware.Steam/peakxr-mp)
#   tools/mp-check.sh --island [mp-dir]       only the island start, from the observers' logs; needs no A
# Exit status: 0 when everything passed, 1 on any FAIL, 2 with no FAIL but a SKIP or UNTESTED (the run did not test
# everything). N/A lines (a game-data absence) and INFO lines do not count.
# UNTESTED: the step ran and passed, but this run never reached what the check is about (a flat A boarded by shortcut,
# B's body never kept the food, A's arms off the tracked pose, A's hunger on B never above 0.01 in the eat step).
# EXPECTED (space-separated checkpoint names) replaces the list of checkpoints A must write, for a fixture or a partial
# run; unset or empty, every checkpoint MpScript writes is expected.
# NA_OK (space-separated, default "scene-button kick-mode") names checkpoints whose SKIP is a game-data absence and
# prints N/A instead.
# Shots: B must shoot every checkpoint it answered and every shot request A wrote (b-shots.jsonl); a peer shot taken
# more than 0.5 s after A asked is marked weak: it may show a later moment than the one A meant.
# Tolerances: POS_TOL (m, default 1.0) for the player's position, LAND_TOL (m, default 1.5) for dropped/thrown items
# and the ping point, LAG_TOL (s, default 1.0) for B to receive what A did after the checkpoint, HOLD (s, default 2.0,
# A's CheckpointHold) for how late B may answer a checkpoint while A still stands still.
# --modded-b: B ran PeakXR flat (docs/testing.md, "Modded B"). Instead of "no pose anywhere" it checks B's
# handshake, the pose stream from A on either path: event 151 (to older PeakXR builds) or the ride, the trailing item
# of A's character update (to peers with handshake bit 17). The mean rate over the seconds with packets must lie
# between RATE_MIN and RATE_MAX per second, defaults 2 and 45: the ride runs at up to 40/s plus at most one tick of
# grace duplicates. Then A's avatar hands on B within HAND_TOL (m, default 0.25) of A's tracked hands, A's avatar on B
# bending at most GLANCE_LEAN (degrees, default 6) while A glances, that B sent no 151, ran flat and logged no mod
# errors. The ride itself is asserted: B counted ride updates (b-summary.json ride), A counted sentRide (a-done.json),
# and net.pose on B carries no "pose ride off" reason. Every other check is the same as the default (vanilla B) mode,
# which instead requires no event 151 and no ride on B, and no pose sent by A.
# Three clients (docs/testing.md, "Three clients"): with a c-summary.json from the vanilla third observer C
# (-mprole c), C is judged only when the file belongs to this run: its lobbyTime within 1 s of B's, or C never joined
# and ended at or after B's lobby time. An older one prints one INFO line and is ignored; one jq cannot read FAILs.
# A current one needs --modded-b, and then C must have joined, run vanilla, seen A and B, logged no errors and no
# event 151, kept its quicksave, and seen A's rides go by.
# Island start (#345): "island-bounce" fails a friend that loaded anything but the island once after the load RPC, and
# names the room update that sent it back to the airport; "island-copy" fails a client on the island that missed a
# player of the room for COPY_WAIT seconds (default 30) and never got them back. A hosting observer gets one INFO line: what it wrote
# to the room between the RPC and the scene. A log without island lines (an older observer) prints UNTESTED.
# Stance judges (design 7.2, 7.4: vr.306, vr.316, vr.314 on an MP run) print one line per window under a judge word.
# A word in ASSERTING prints PASS or FAIL and counts toward the exit status; any other prints RECORD <word> <value> and
# does not. RECORD_ONLY words are record-only by design and never assert. The last line lists the words that recorded
# and are in neither list. SYNC_DELAY (s, default 0.15) shifts A's trace for the copy's hip on a vanilla B (the game's
# own sync), POSE_DELAY (s, default 0.1, PoseRate.Delay) for what else a modded B reads off the pose stream. The bend and
# torso of the copy are held against everything A did in the last POSE_LAG s (default 0.35): the delay, the sends, two
# frames and the physics step together measured 0.14 to 0.2 s in b62.
set -euo pipefail

# Judge words that assert, as StanceJudges.Asserting does on A. Each unit that makes a judge hold appends its words here.
ASSERTING="I10:walk-into I10:stand-on gait-snap gait-held-turn I14 I8-torso I7B I8 vr.306-vanilla I14-lookdown I14-glance vr.316-lookdown-modded vr.314-peer-idle vr.509b-peer-prop"
RECORD_ONLY="vr.313-copy slide"

MODDED=false
ISLAND_ONLY=false
if [[ "${1:-}" == "--modded-b" ]]; then
    MODDED=true
    shift
elif [[ "${1:-}" == "--island" ]]; then
    ISLAND_ONLY=true
    shift
fi
DIR="${1:-$HOME/.var/app/com.valvesoftware.Steam/peakxr-mp}"
POS_TOL="${POS_TOL:-1.0}"
LAND_TOL="${LAND_TOL:-1.5}"
LAG_TOL="${LAG_TOL:-1.0}"
HOLD="${HOLD:-2.0}"
HAND_TOL="${HAND_TOL:-0.25}"
RATE_MIN="${RATE_MIN:-2}"
RATE_MAX="${RATE_MAX:-45}"
GLANCE_LEAN="${GLANCE_LEAN:-6}"
SYNC_DELAY="${SYNC_DELAY:-0.15}"
POSE_DELAY="${POSE_DELAY:-0.1}"
POSE_LAG="${POSE_LAG:-0.35}"
COPY_WAIT="${COPY_WAIT:-30}"
A="$DIR/a-checkpoints.jsonl"
B="$DIR/b-observer.jsonl"
SUM="$DIR/b-summary.json"
DONE="$DIR/a-done.json"
REQ="$DIR/a-requests.jsonl"
BSHOTS="$DIR/b-shots.jsonl"
ASHOTS="$DIR/a-shots.jsonl"
EXPECTED="${EXPECTED:-}"
NA_OK="${NA_OK:-scene-button kick-mode}"

# The island start of one observer ($1 its log, $2 its name): the lines of this run after its first lobby line.
island() {
jq -nr --slurpfile l "$1" --arg who "$2" --argjson wait "$COPY_WAIT" '
def r1: . * 10 | round / 10;
(([$l[] | select(.type == "lobby") | .t] | first) // 0) as $lobby
| [$l[] | select(.t != null and .t >= $lobby)] as $run
| [$run[] | select(.type == "island")] as $isl
| ([$isl[] | select(.what == "rpc")] | first) as $rpc
| if $rpc == null then "UNTESTED island-bounce \($who): no island start in its log (an older observer, or the run ended in the airport)"
  else
    # Two minutes cover the slowest bounce; a later trip to the airport is the end of the run.
    [$isl[] | select(.t >= $rpc.t and .t < $rpc.t + 120)] as $after
    | [$after[] | select(.what == "loaded")] as $loaded
    | if $rpc.master then
        ([$after[] | select(.what == "wrote" and (.name | test("(^|, )curScn(,|$)")))] | first) as $scene
        | ([$after[] | select(.what == "wrote" and ($scene == null or .t < $scene.t)) | "\(.name) at \(.t - $rpc.t | r1) s"]) as $between
        | "INFO island \($who) hosted: wrote the scene \(if $scene == null then "never" else "\($scene.t - $rpc.t | r1) s after the RPC" end), other room writes before it: \(if $between == [] then "none" else $between | join("; ") end)"
      else
        # A friend loads the island by itself; PUN loads a level for it only when a room update finds another scene.
        ([$after[] | select(.what == "load" and .name != $rpc.name)] | first) as $back
        | ([$after[] | select(.what == "update" and $back != null and .t <= $back.t)] | last) as $why
        | (if $loaded == [] and $run[-1].t < $rpc.t + 120 then "UNTESTED island-bounce \($who): the log ends \($run[-1].t - $rpc.t | r1) s after the RPC, before any load"
           elif $loaded == [] then "FAIL island-bounce \($who): \($rpc.name) not loaded within 120 s of the RPC"
           elif [$loaded[].name] == [$rpc.name] then "PASS island-bounce \($who): loaded \($rpc.name) once, \($loaded[0].t - $rpc.t | r1) s after the RPC"
           else "FAIL island-bounce \($who): loaded \([$loaded[].name] | join(", ")) after one RPC\(if $back == null then "" else "; sent to \($back.name) \($back.t - $rpc.t | r1) s after it by a room update of \($why.name // "nothing seen") while curScn still read \($why.curScn // "nothing")" end)" end)
      end,
    ([$loaded[] | select(.name == $rpc.name)] | last) as $up
    | if $up == null then empty
      else
        ($run[-1].t) as $end
        | [$run[] | select(.type == "copies")] as $c
        # The state held at $up, then every change after it, each lasting until the next or the end of the log.
        | (([$c[] | select(.t < $up.t)] | last) as $at | (if $at == null then [] else [$at + {t: $up.t}] end) + [$c[] | select(.t >= $up.t)]) as $states
        | [range(0; $states | length) as $i | $states[$i] + {until: ($states[$i + 1].t // $end)}] as $spans
        # Merge neighbours that both miss a player, so a change from 2 missing to 1 does not restart the clock.
        | (reduce $spans[] as $s ([]; if $s.copies < $s.players then (if length > 0 and .[-1].until == $s.t then .[-1].until = $s.until else . + [$s] end) else . end)
           | map(. as $g | . + {back: any($states[]; .t >= $g.until and .players > 0 and .copies >= .players)})) as $gaps
        | ($gaps | max_by(.until - .t)) as $gap
        | ([$gaps[] | select((.back | not) and .until - .t >= $wait)] | first) as $lost
        | if $states == [] then "UNTESTED island-copy \($who): no copies line"
          elif $lost != null then
            "FAIL island-copy \($who): a player has no scout here, \($lost.until - $lost.t | r1) s from \($lost.t - $up.t | r1) s after its last island load, and none came back"
          elif $end - $up.t < $wait then "UNTESTED island-copy \($who): only \($end - $up.t | r1) s on the island"
          else "PASS island-copy \($who): longest without a scout of another player \(if $gap == null then 0 else $gap.until - $gap.t | r1 end) s, in \($end - $up.t | r1) s on the island" end
      end
  end' 2>/dev/null || echo "FAIL island $2: jq could not read $1"
}

# PASS/FAIL lines to the exit status: 1 on any FAIL, 2 on a SKIP or UNTESTED, else 0.
verdict_exit() {
    if grep -q '^FAIL' <<<"$1"; then
        exit 1
    elif grep -qE '^(SKIP|UNTESTED) ' <<<"$1"; then
        exit 2
    fi
}

if [[ "$ISLAND_ONLY" == true ]]; then
    out=""
    for who in B C; do
        log="$DIR/${who,,}-observer.jsonl"
        [[ -s "$log" ]] && out+="$(island "$log" "$who")"$'\n'
    done
    [[ -n "$out" ]] || out="FAIL no b-observer.jsonl or c-observer.jsonl in $DIR"
    echo "${out%$'\n'}"
    verdict_exit "$out"
    exit 0
fi

for f in "$A" "$B" "$SUM"; do
    [[ -s "$f" ]] || { echo "FAIL missing $f"; exit 1; }
done

checks() {
# A's checkpoints, each joined with B's checkpoint of the same name, become one result line per check. What B
# received for a step is read from B's own rpc lines in the step's time window, not the checkpoint's capped list:
# "seen" runs from B's previous checkpoint to this one plus LAG_TOL (an RPC can land just after B's snapshot), and
# "after" runs on to B's next checkpoint, for the checks that something must never arrive.
jq -nr --slurpfile a "$A" --slurpfile b "$B" --slurpfile s "$SUM" \
    --argjson pos "$POS_TOL" --argjson land "$LAND_TOL" --argjson lag "$LAG_TOL" --argjson hold "$HOLD" \
    --argjson modded "$MODDED" --argjson handTol "$HAND_TOL" --argjson glanceLean "$GLANCE_LEAN" --argjson rateMin "$RATE_MIN" --argjson rateMax "$RATE_MAX" \
    --slurpfile done <(if [[ -s "$DONE" ]] && jq -e . "$DONE" >/dev/null 2>&1; then cat "$DONE"; else echo '{}'; fi) \
    --slurpfile req <(if [[ -s "$REQ" ]]; then cat "$REQ"; fi) \
    --slurpfile bshots <(if [[ -s "$BSHOTS" ]]; then cat "$BSHOTS"; fi) \
    --slurpfile ashots <(if [[ -s "$ASHOTS" ]]; then cat "$ASHOTS"; fi) \
    --argjson haveBShots "$([[ -e "$BSHOTS" ]] && echo true || echo false)" \
    --arg expectedEnv "$EXPECTED" --arg naOk "$NA_OK" \
    --arg asserting "$ASSERTING" --arg recordOnly "$RECORD_ONLY" \
    --argjson syncDelay "$SYNC_DELAY" --argjson poseDelay "$POSE_DELAY" --argjson poseLag "$POSE_LAG" '
def dist($p; $q): [range(0; 3) | ($p[.] - $q[.]) * ($p[.] - $q[.])] | add | sqrt;
def flat($p; $q): [0, 2 | ($p[.] - $q[.]) * ($p[.] - $q[.])] | add | sqrt;
# A field missing from a line (null) prints as "missing" instead of stopping the whole report.
def r2: if . == null then "missing" else . * 100 | round / 100 end;
def letters: ascii_downcase | gsub("[^a-z]"; "");
# The PeakXR handshake value (src/PeakXR.Core/PeerTable.cs Handshake): protocol in the low 16 bits, bit 16 = in VR.
def hs_protocol: . % 65536;
def hs_vr: ((. / 65536) | floor) % 2 == 1;
# Checkpoints where A stands still with tracked arms (no ragdoll, emote, climb or carry), for the hand comparison.
def handcps: ["walk-to-host", "ping", "regroup", "grab", "pickup", "holster", "two-hand"];
# --modded-b: B runs PeakXR flat. Its own side of the pose sync, read from b-summary.json and the handshake and
# checkpoint lines; replaces the vanilla "B received no event 151" check. The pose block counts both paths (event 151
# and the ride); an older observer wrote only pose151.
def moddedb:
  ($s[0]) as $sum | ($sum.peakxr // {}) as $px | ($px.pose // $px.pose151 // {}) as $ps | ($ps.results // {}) as $res
  | (($done[0].sent151 // 0) + ($done[0].sentRide // 0)) as $sent
  | [$b[] | select(.type == "handshake")] as $hs
  | ([$b[] | select(.type == "checkpoint")] | map({key: .name, value: .}) | from_entries) as $bcp
  | if $sum.peakxrLoaded == null then "FAIL b-summary.json has no modded-B fields (old observer? mise run build-observer)"
    elif $sum.peakxrLoaded != true then "FAIL B has no PeakXR loaded: install it (docs/testing.md, Modded B) or drop --modded-b"
    else
    "PASS B runs PeakXR \($px.version) (PEAKXR_RUNTIME=\($px.runtime))",
    (if $px.runtime == "Disabled" and ($px.vrEverActive | not) and ($sum.xrEverActive | not) and ($sum.stereoEver | not)
     then "PASS B stayed flat: runtime Disabled, no VR session, no XR device, no stereo camera"
     else "FAIL B did not stay flat: runtime \($px.runtime), VR session \($px.vrEverActive), XR device \($sum.xrEverActive), stereo camera \($sum.stereoEver)" end),
    ([$px.features[]? | select(.state != "Active" and .reason != "VR disabled" and .reason != "not requested")] as $bad
     | ([$px.features[]? | select(.id == "xr.bootstrap")] | first) as $xr
     | if ($px.features // []) == [] then "FAIL B logged no PeakXR feature report"
       elif $bad != [] then "FAIL PeakXR features on B: \($bad | map("\(.id) \(.state) (\(.reason))") | join(", "))"
       elif $xr == null or $xr.state != "Skipped" then "FAIL xr.bootstrap on B is \($xr.state // "missing"), not Skipped"
       else "PASS PeakXR features on B: every VR-only one skipped, none failed" end),
    "INFO PeakXR active on B: \([$px.features[]? | select(.state == "Active") | .id] | join(", ")); patched methods per feature: \($px.patches // {} | to_entries | map("\(.key) \(.value)") | join(", "))",
    (([$hs[] | select(.b != null and (.b | hs_protocol) > 0 and (.b | hs_vr | not))] | first) as $mine
     | ([$hs[] | select(.a != null and (.a | hs_vr))] | first) as $theirs
     | if $mine == null then "FAIL B never published a flat PeakXR handshake (the PeakXR property without the VR bit)"
       elif $theirs == null then "FAIL B never saw a VR handshake from A"
       elif ($mine.b | hs_protocol) != ($theirs.a | hs_protocol) then "FAIL handshake protocols differ: B \($mine.b | hs_protocol), A \($theirs.a | hs_protocol)"
       else "PASS handshake: B \($mine.b) (flat), A \($theirs.a) (VR), protocol \($mine.b | hs_protocol)" end),
    (($res.Accepted // 0) as $acc
     | if ($px.acceptProbe | not) then "FAIL B could not probe PeakXR.Core.RemotePoseStream.Accept"
       elif ($ps.received // 0) == 0 then "FAIL B received no pose from A (event 151 or ride)"
       elif $acc == 0 then "FAIL PeakXR on B accepted none of the \($ps.received) pose packets"
       else "PASS B received \($ps.received) pose packets from A, PeakXR accepted \($acc)" end),
    (if ($res.Malformed // 0) > 0 then "FAIL PeakXR on B rejected \($res.Malformed) pose packet(s) from A as malformed or implausible" else empty end),
    (if ($ps.received // 0) == 0 then empty
     elif $ps.meanBusy >= $rateMin and $ps.meanBusy <= $rateMax
     then "PASS pose rate on B: \($ps.meanBusy | r2)/s over the \($ps.busySeconds) s with packets (limits \($rateMin) to \($rateMax))"
     else "FAIL pose rate on B: \($ps.meanBusy | r2)/s over the \($ps.busySeconds) s with packets, outside \($rateMin) to \($rateMax)" end),
    # Received time is B main-thread time: a screenshot or a level load bunches packets, and the bucket then limits them.
    "INFO pose stream on B: peak \($ps.peak1s // 0) in 1 s (receiver cap 60/s, burst 10), \($res.RateLimited // 0) rate-limited, \($res.OutOfOrder // 0) out of order, \(($ps.received // 0) - ([$res[]] | add // 0)) dropped before the stream",
    (if $sent == 0 then empty
     elif ($ps.received // 0) * 2 >= $sent then "PASS B received \($ps.received) of the \($sent) pose packets A sent"
     else "FAIL B received only \($ps.received) of the \($sent) pose packets A sent" end),
    # The ride (#267): the pose of A as the trailing item of its character update, counted by RideProbe on B.
    (if $sum.ride == null then "FAIL b-summary.json has no ride count (old observer? mise run build-observer)"
     elif ($sum.ride.updates // 0) == 0 then "FAIL B received no pose ride (A sent event 151 only, or the ride is off: see the [compat] reason of net.pose on both sides)"
     else "PASS B received \($sum.ride.updates) pose rides (\($sum.ride.bytes) bytes) from actor \($sum.ride.actor)" end),
    (if ($done[0] | length) > 0 and ($done[0].sentRide // 0) == 0
     then "FAIL A sent no pose ride: the pose went as event 151 only (see the [compat] reason of net.pose on A)" else empty end),
    (([$px.features[]? | select(.id == "net.pose" and ((.reason // "") | startswith("pose ride off")))] | first) as $off
     | if $off == null then empty else "FAIL net.pose on B: \($off.reason)" end),
    "INFO pose paths on B: \($sum.ride.updates // 0) character updates carried a ride, \($px.pose151.received // 0) event 151",
    ([$a[] | select(.status == "pass" and (.name as $n | handcps | index($n)))
      | . as $x | $bcp[$x.name] as $y
      | if $x.poseL == null or $x.poseR == null then "UNTESTED \($x.name) hands: the arms of A were off the tracked pose"
        elif $y == null then "FAIL \($x.name) hands: B logged no checkpoint"
        elif ($y.vrDriven | not) then "FAIL \($x.name) hands: B did not drive the avatar of A from its pose"
        elif $y.boneL == null or $y.boneR == null then "FAIL \($x.name) hands: B logged no hand bones of A"
        # A hand holding an item is judged against the own hand bone of A (what the client of A shows: the item
        # follows the controller free of an arm that cannot reach it); a free hand against the tracked pose of A.
        else ([dist($y.boneL; $x.poseL), dist($y.boneR; $x.poseR)] | max) as $et
          | (if $x.boneL == null or $x.boneR == null then null else [dist($y.boneL; $x.boneL), dist($y.boneR; $x.boneR)] | max end) as $ebv
          | ([(if ($x.holdL // false) and $x.boneL != null then dist($y.boneL; $x.boneL) else dist($y.boneL; $x.poseL) end),
              (if ($x.holdR // false) and $x.boneR != null then dist($y.boneR; $x.boneR) else dist($y.boneR; $x.poseR) end)] | max) as $e
          | ([(if $x.holdL // false then "left" else empty end), (if $x.holdR // false then "right" else empty end)] | join("+")) as $held
          | (if $ebv == null then "?" else ($ebv | r2) end) as $eb
          | (if $x.boneHead == null or $y.boneHead == null then "?" else dist($y.boneHead; $x.boneHead) | r2 end) as $eh
          | "\(if $e <= $handTol then "PASS" else "FAIL" end) \($x.name) hands: on B \($e | r2) m from what A shows (\(if $held == "" then "both free, tracked pose" else "\($held) holding, own bone" end)); \($et | r2) m from the tracked hands of A, \($eb) m from its own hand bones, head bone \($eh) m\(if $x.settle == null then "" else "; " + $x.settle end)\(if ($x.kept | type) == "string" then " after the hand came back to the side, before that: " + $x.kept else "" end)\(if $x.stance == null then "" else "; " + $x.stance end)"
        end]) as $lines
    | ($lines[], (if any($lines[]; startswith("PASS")) then empty
                  else "FAIL hands: no checkpoint compared the avatar hands of A on B (\(handcps | join(", ")))" end)),
    # #363: B drops the arms of A at the edge of its view once a hand leaves the box Unity culls the body by.
    ([handcps[] as $n | $bcp[$n] // empty | select(.vrDriven == true)] as $c
     | if $c == [] then empty
       elif any($c[]; .handsBoxed == null) then "FAIL hands-boxed: B wrote no handsBoxed (old observer?)"
       else ($c | map(select(.handsBoxed == false) | .name)) as $out
         | if $out == [] then "PASS hands-boxed: both hands of A lie in the cull box of its body on B at all \($c | length) checkpoint(s)"
           else "FAIL hands-boxed: a hand of A lies outside the cull box of its body on B (half \($c[0].cullHalf), hip units) at \($out | join(", "))" end
       end),
    # Without a fresh pose the friend keeps the box of the game, 1.135 hip units ahead (the prefab).
    ([$bcp[] | select(.vrDriven == false and .cullHalf != null)] as $c
     | if $c == [] then empty
       else ($c | map(select(.cullHalf[2] > 1.2) | .name)) as $wide
         | if $wide == [] then "PASS cull-box-back: the body of A on B has the cull box of the game at all \($c | length) checkpoint(s) without a fresh pose"
           else "FAIL cull-box-back: the body of A on B kept the wide cull box with no fresh pose at \($wide | join(", "))" end
       end),
    (if $sum.sent151 == 0 then "PASS B sent no event 151" else "FAIL B sent event 151 \($sum.sent151) time(s)" end),
    (if $sum.bepinexErrors == 0 then "PASS B logged no PeakXR or BepInEx errors"
     else "FAIL B logged \($sum.bepinexErrors) mod error(s): \($sum.firstBepinexErrors | map(.e) | join(" | "))" end),
    (if ($px.warnings // 0) == 0 then empty
     else "INFO PeakXR warned \($px.warnings) time(s) on B: \($px.firstWarnings | map(.e) | join(" | "))" end)
    end;
# Every checkpoint MpScript writes (SelfTestRunner.MpTest.cs); one A never wrote means its script stopped early.
# EXPECTED replaces the list (a fixture, a partial run).
def expected: if $expectedEnv != "" then $expectedEnv | split(" ") | map(select(. != ""))
  # A filtered run names its steps in the join.
  elif ($a | any(.name == "join" and .only != null)) then ($a | map(select(.name == "join")) | first | .only)
  else ["join", "eyes-airport", "walk-to-host", "emote", "scene-button", "board", "eyes-beach", "regroup", "ping", "ping-seen", "vr.632-peer-gaze", "vr.306-glance-peer", "vr.316-peer-stance", "vr.314-idle-eyes", "vr.363-peer-arm-edge", "luggage", "grab",
  "drop", "pickup", "throw", "vr.249b-mp-button-throw", "vr.321b-mp-drop-on-friend", "eat", "holster", "climb", "two-hand", "vr.509b-mp-free-item-prop", "rope-remote-grab", "feed", "feed-fetch-front", "feed-held-ahead", "feed-bag-aside", "feed-side", "feed-refuse", "reach-deny", "reach-look", "reach", "vr.586-cannibal-hold",
  "vr.421-reach-out-cone", "vr.422-reach-out-idle", "vr.423-reach-out-hands-full", "vr.425-reach-out-grace-fist", "vr.424-reach-out-far",
  "kick-mode", "carry", "pack", "vr.330-pack-stash", "vr.434-point-friend-pack", "carry-pack", "vr.592-mp-pack-carry", "vr.593-mp-pack-two-held", "vr.317b-mp-jetpack-held", "vr.673-mp-belt-order", "feed-dagger-dwell", "pal-jump", "vr.420-reach-out-ledge", "campfire-far", "spectate",
  "save-untouched"] end;
def naok: $naOk | split(" ") | map(select(. != ""));
# The level angle (degrees) between two [x, z] directions; 180 when either has no length.
def flatdeg($a; $b):
  (($a[0] * $a[0] + $a[1] * $a[1]) | sqrt) as $al | (($b[0] * $b[0] + $b[1] * $b[1]) | sqrt) as $bl
  | if $al * $bl == 0 then 180
    else ((($a[0] * $b[0] + $a[1] * $b[1]) / ($al * $bl)) | if . > 1 then 1 elif . < -1 then -1 else . end
          | acos * 180 / 3.14159265) end;
# A field this observer writes, or a FAIL naming it for an older observer.
def need($y; $check; $field): if $y[$field] == null then "FAIL \($check): B wrote no \($field) (old observer?)" else empty end;
($b | map(select(.type == "checkpoint")) | sort_by(.t)) as $bcps
| ($bcps | map({key: .name, value: .}) | from_entries) as $bcp
| ($b | map(select(.type == "rpc") | .rpc)) as $rpcs
| ($b | map(select(.type == "sample"))) as $samples
| ($s[0]) as $sum
| ($a | map(select(.name == "join")) | first) as $join
| def prevT($y): ([$bcps[] | select(.t < $y.t) | .t] | max) // 0;
  def nextT($y): ([$bcps[] | select(.t > $y.t) | .t] | min) // 1e18;
  # When the network spoke again, if B heard nothing from it for 2 s or more around its checkpoint, else null. The Wi-Fi
  # of the test machine changes access point about once a round, and nothing arrives for 5 s (b62, r1: the DropItemRpc
  # of vr.423 came 1.8 s late with 50 other events).
  def back($y):
    if $y.events == null then null
    else ([$samples[] | select(.events == $y.events) | .t] | min) as $from
      | ([$samples[] | select(.t > $y.t and .events > $y.events) | .t] | min) as $to
      | if $from == null or $to == null or $to - $from < 2 then null else $to end end;
  def seen($y): prevT($y) as $p | [$rpcs[] | select(.t > $p and .t <= $y.t + $lag)];
  def after($y): prevT($y) as $p | nextT($y) as $n | [$rpcs[] | select(.t > $p and .t < $n)];
  def from_a: select(.local | not);
  # A reach for the pack of B passes behind or beside them: it must never feed them (#119, the front rule).
  def pack_reach_fed($x; $y):
    if any(seen($y)[]; .name == "SendFeedDataRPC")
    then "FAIL \($x.name): B got a feed RPC (SendFeedDataRPC) while A reached for its pack"
    else "PASS \($x.name): no feed while A reached for its pack" end;
  def prevcp($y): [$bcps[] | select(.t < $y.t)] | last;
  # Where B sees A and what A holds, at a checkpoint B answered.
  def placed($x; $y):
    (if $x.pos == null or $y.pos == null then "FAIL \($x.name) position: missing"
     else dist($x.pos; $y.pos) as $d
       | "\(if $d <= $pos then "PASS" else "FAIL" end) \($x.name) position: \($d | r2) m apart" end),
    (if $x.heldId == $y.itemId then "PASS \($x.name) held item: \($y.item // "none")"
     else
       # B can write its checkpoint before the equip RPC from A arrives: accept the first matching B sample within LAG_TOL,
       # counted from the end of a silent network.
       back($y) as $back
       | ([nextT($y), ($back // $y.t) + $lag] | min) as $until
       | ([$samples[] | select(.t >= $y.t and .t <= $until and .itemId == $x.heldId)] | first) as $late
       | if $late != null then
           "PASS \($x.name) held item: \($late.item // "none") after \(($late.t - $y.t) | r2) s (network lag\(if $back == null then "" else ", B heard nothing until \($back - $y.t | r2) s after it" end))"
         else "FAIL \($x.name) held item: A \($x.item // "none") (\($x.heldId)), B sees \($y.item // "none") (\($y.itemId)) for \($until - $y.t | r2) s" end
     end);
  # B on the level of A: checked for a board A passed and for one it skipped (a VR A boarded by shortcut, #96).
  def boardScene($x; $y):
    if $y.scene != null and $y.scene != "Airport" and $y.scene == $x.scene then "PASS board: B is on \($y.scene) too"
    else "FAIL board: A on \($x.scene), B on \($y.scene)" end;
  # One line per step-specific check, for a checkpoint A passed and B answered.
  def step($x; $y):
    if $x.name == "walk-to-host" or $x.name == "regroup" then
      (if $y.localPos == null then "FAIL \($x.name): B logged no position of its own"
       else flat($y.pos; $y.localPos) as $d
         | "\(if $d <= 1.5 + $pos then "PASS" else "FAIL" end) \($x.name): B sees A \($d | r2) m away (goal 1.5)" end)
    elif $x.name == "emote" then
      (($x.note // "") | (capture("hovered .(?<e>[A-Za-z ]*)") | .e) // "" | letters) as $want
      | [seen($y)[] | from_a | select(.name == "RPCA_PlayRemove") | .args[0].s // ""] as $got
      | if $want == "" then "FAIL emote: A named no emote in its note"
        elif any($got[]; letters | contains($want)) then "PASS emote: B saw A play \($want)"
        else "FAIL emote: A played \($want), B saw \($got)" end
    elif $x.name == "ping" then
      ([seen($y)[] | from_a | select(.name == "ReceivePoint_Rpc") | .args[0]] as $pts
      | if $pts == [] then "FAIL ping: B got no ReceivePoint_Rpc from A"
        elif $x.ping == null then "FAIL ping: A logged no ping point"
        else ([$pts[] | dist(.; $x.ping)] | min) as $d
          | "\(if $d <= $land then "PASS" else "FAIL" end) ping: B got the point \($d | r2) m from where A saw it" end),
      # The RPC finishing says nothing of a marker: its distance check can drop it (PointPinger.cs:91, #130).
      ([$b[] | select(.type == "ping-probe" and (.local | not) and .t > prevT($y) and .t <= $y.t + $lag)] | last) as $pr
      | if $pr == null then "FAIL ping marker: B logged no ping probe for ping from A (old observer?)"
        elif ($pr.expected | not) then "FAIL ping marker: the game on B drops it at \($pr.distance | r2) m (line blocked \($pr.blocked))"
        else
          (if $pr.marker and $pr.rendererOn and $pr.layerSeen then "PASS ping marker: B has the marker of A, renderer on, in the camera mask, scale \($pr.scale | r2)"
           else "FAIL ping marker: marker \($pr.marker), renderer on \($pr.rendererOn), in the camera mask \($pr.layerSeen)" end),
          (if $pr.visible and $pr.inView then "PASS ping visible: B draws it in view, clear line from its camera \($pr.clearLine)"
           else "FAIL ping visible: renderer visible \($pr.visible), in the view \($pr.inView), clear line \($pr.clearLine)" end)
        end
    elif $x.name == "ping-seen" then
      (if any(seen($y)[]; .local and .name == "ReceivePoint_Rpc") then "PASS ping-seen: B sent its ping, and A saw the marker"
       else "FAIL ping-seen: B logged no ReceivePoint_Rpc of its own" end),
      (([$b[] | select(.type == "ping-probe" and .local and .t > prevT($y) and .t <= $y.t + $lag)] | last) as $pr
       | if $pr == null then "FAIL ping-seen: B logged no ping probe for its own ping (old observer?)"
         elif $pr.marker and $pr.rendererOn then "PASS ping-seen: B has its own marker, visible \($pr.visible)"
         else "FAIL ping-seen: own marker \($pr.marker), renderer on \($pr.rendererOn)" end)
    elif $x.name == "vr.632-peer-gaze" then
      # The pupil offset B draws on the copy of A (_EyePosition) against the gaze A sent, scaled by that copy by its own
      # limits with the signs of the game (EyeGaze.PupilTarget: XMax * right, -YMax * up). The first second of each gaze is
      # the pose delay and the easing. A vanilla B draws the own look of the game.
      if ($modded | not) then "N/A vr.632-peer-gaze: a vanilla B reads no gaze"
      elif ($x.gazes // []) == [] then "FAIL vr.632-peer-gaze: A wrote no gazes"
      else $x.gazes[] as $g
        | [$samples[] | select(.t >= $g[0] + 1 and .t < $g[1])] as $in
        | [$in[] | select(.eye != null and .eyeMax != null)] as $S
        | "gaze (\($g[2] | r2), \($g[3] | r2))" as $at
        | if $in == [] then "FAIL vr.632-peer-gaze: B took no sample during \($at)"
          elif $S == [] then "FAIL vr.632-peer-gaze: B wrote no eye (old observer? mise run build-observer)"
          else ([$S[] | [.eyeMax[0] * $g[2], -.eyeMax[1] * $g[3]] as $want
                 | [(.eye[0] - $want[0] | fabs) - 0.15 * ($want[0] | fabs), (.eye[1] - $want[1] | fabs) - 0.15 * ($want[1] | fabs)] | max] | max) as $over
            | ($S | last) as $l
            | "\(if $over <= 0.01 then "PASS" else "FAIL" end) vr.632-peer-gaze: \($at) from A, B draws the pupils at (\($l.eye[0] | r2), \($l.eye[1] | r2)), want (\($l.eyeMax[0] * $g[2] | r2), \(-$l.eyeMax[1] * $g[3] | r2)) within 15% and 0.01, over \($S | length) sample(s)"
          end
      end
    elif $x.name == "vr.363-peer-arm-edge" then
      # A held a hand up past the box the game culls its body by; B looked until only that arm was in its view (#363).
      if ($modded | not) then "N/A vr.363-peer-arm-edge: a vanilla B moves no tracked arm"
      else ([$b[] | select(.type == "arm-edge" and .t > prevT($y) and .t <= $y.t + $lag)] | last) as $e
        | if $e == null or $e.staged == 0 then "FAIL vr.363-peer-arm-edge: B wrote no look at the raised arm (old observer? mise run build-observer)"
          elif $e.staged < 30 then "UNTESTED vr.363-peer-arm-edge: B had only the raised arm in view for \($e.staged) of 30 frames, drawn in \($e.drawn)"
          elif $e.drawn == $e.staged then "PASS vr.363-peer-arm-edge: B draws the raised arm of A at (\($e.hand[0] | r2), \($e.hand[1] | r2)) of its view in all \($e.staged) frames with the box of the game out of view"
          else "FAIL vr.363-peer-arm-edge: B culls the body of A in \($e.staged - $e.drawn) of \($e.staged) frames with the raised hand at (\($e.hand[0] | r2), \($e.hand[1] | r2)) of its view: the arm vanishes" end
      end
    elif $x.name == "vr.306-glance-peer" then
      # A glances with its body left behind; its copy here faces the look (src/PeakXR/Sandbox/SelfTestRunner.MpTest.cs).
      # A vanilla B: its verdicts are the vr.306-vanilla and I8 words over the whole-glance windows (peers below).
      if ($modded | not) then empty
      else [$x.glances[]? as $w | $b[] | select(.type == "lean" and .t >= $w[0] and .t <= $w[1]) | .deg] as $deg
        | if $deg == [] then "FAIL vr.306-glance-peer: B logged no bend of A during the glances"
          elif ($deg | max) <= $glanceLean then "PASS vr.306-glance-peer: A on B bent at most \($deg | max | r2) deg over \($deg | length) samples while A glanced (limit \($glanceLean))"
          else "FAIL vr.306-glance-peer: A on B bent \($deg | max | r2) deg while A glanced, want \($glanceLean): the head is read off the look" end
      end
    elif $x.name == "board" then
      boardScene($x; $y),
      (if ($x.note // "") | test("shortcut") then "UNTESTED board: A did not board by hand: \($x.note)" else empty end)
    elif $x.name == "luggage" then
      ((($x.note // "") | capture("opened (?<n>[0-9]+)") | .n | tonumber) // 0) as $n
      | ([seen($y)[] | select(.name == "OpenLuggageRPC")] | length) as $got
      | if $n == 0 then "FAIL luggage: A passed the step with no case opened (older A build?)"
        else
          (if $got >= $n then "PASS luggage: B saw \($got) OpenLuggageRPC for \($n) case(s) A opened"
           else "FAIL luggage: A opened \($n) case(s), B saw \($got) OpenLuggageRPC" end),
          # Each case A opened must be open on B where A saw it: the cases can stand far apart.
          (need($y; "luggage"; "openLuggage")
           // if $x.openedAt == null then "FAIL luggage: A wrote no openedAt (older A build?)"
              else [$x.openedAt[] | . as $at | select(all($y.openLuggage[]; dist(.; $at) > 0.5))] as $shut
              | if $shut == [] then "PASS luggage: B sees open each of the \($x.openedAt | length) case(s) A opened, where A opened it"
                else "FAIL luggage: B sees \($shut | length) of the \($x.openedAt | length) case(s) A opened shut or gone: \($shut | map(map(r2)))" end
              end)
        end
    elif $x.name == "vr.321b-mp-drop-on-friend" then
      (if any(seen($y)[]; (.local | not) and .name == "DropItemRpc") then "PASS vr.321b-mp-drop-on-friend: B got DropItemRpc from A"
       else "FAIL vr.321b-mp-drop-on-friend: B got no DropItemRpc from A" end),
      (if $y.localFell == null then "FAIL vr.321b-mp-drop-on-friend: B wrote no localFell (old observer?)"
       elif $y.localFell then "FAIL vr.321b-mp-drop-on-friend: B fell with the item on its foot"
       else "PASS vr.321b-mp-drop-on-friend: B did not fall with the item on its foot" end)
    elif $x.name == "drop" or $x.name == "throw" then
      (if any(seen($y)[]; (.local | not) and .name == "DropItemRpc") then "PASS \($x.name): B got DropItemRpc from A"
       else "FAIL \($x.name): B got no DropItemRpc from A" end),
      # A threw beside B, never at B (#310: at 1.4 m the item stopped on B): its aim stands at least 45 degrees off the line
      # from the eye of A, which picked it (60 or more), to where B stands, and where it landed lies within 35 degrees
      # of that aim. The body of A stands up to 0.3 m behind the eye: from there a fair throw read 44 (b64, r1).
      (if $x.name != "throw" then empty
       elif $x.aim == null then "FAIL throw: A wrote no aim (older A build?)"
       elif $x.landing == null or $y.localPos == null then "FAIL throw: no landing from A or no position of B"
       else [$x.landing[0] - $x.pos[0], $x.landing[2] - $x.pos[2]] as $f
         | ($x.throwEye // $x.pos) as $eye
         | [$y.localPos[0] - $eye[0], $y.localPos[2] - $eye[2]] as $t
         | [$x.aim[0], $x.aim[2]] as $a
         | (($f[0] * $f[0] + $f[1] * $f[1]) | sqrt) as $fl
         | flatdeg($f; $a) as $off
         | flatdeg($a; $t) as $beside
         | "\(if $fl >= 1.5 and $off <= 35 and $beside >= 45 then "PASS" else "FAIL" end) throw: landed \($fl | r2) m out, \($off | round) deg off the aim, aimed \($beside | round) deg beside B" end)
    # A button throw from A, a client, released mid-flick (#30): no charge reaches the master, so it adds no force along its
    # lagging copy of the look, and the item lands along the aim, well off the look.
    elif $x.name == "vr.249b-mp-button-throw" then
      ([seen($y)[] | from_a | select(.name == "DropItemRpc")] | last) as $drop
      | if $drop == null then "FAIL \($x.name): B got no DropItemRpc from A"
        elif $x.aim == null or $x.look == null or $x.landing == null then "FAIL \($x.name): A wrote no aim, look or landing (older A build?)"
        else [$x.landing[0] - $x.pos[0], $x.landing[2] - $x.pos[2]] as $f
          # The first 0.25 s of the flight on this copy of the host, when A wrote it: at rest the item has bounced and rolled.
          | (if $x.flight != null then [$x.flight[0], $x.flight[2]] else $f end) as $f
          | flatdeg($f; [$x.aim[0], $x.aim[2]]) as $offAim
          | flatdeg($f; [$x.look[0], $x.look[2]]) as $offLook
          | if $drop.args[0] != 0 then "FAIL \($x.name): A sent charge \($drop.args[0]), so the master added force along its copy of the look"
            elif $offAim > 20 then "FAIL \($x.name): \(if $x.flight != null then "flew" else "landed" end) \($offAim | round) deg off the aim (want 20 or less)"
            elif $offLook < 45 then "FAIL \($x.name): landed \($offLook | round) deg off the look (want 45 or more)"
            else "PASS \($x.name): charge 0, landed \($offAim | round) deg off the aim, \($offLook | round) deg off the look" end
        end
    elif $x.name == "eat" then
      (if any(seen($y)[]; (.local | not) and .name == "Consume") then "PASS eat: B saw A consume it"
       else "FAIL eat: B got no Consume from A" end),
      # B view of the hunger of A (SyncStatusesRPC): it must fall from the highest B sampled in the step. The step sets
      # the hunger of A to 0.5 before eating (EatHeld), so the checkpoint before it is no baseline (#312).
      (([$samples[] | select(.t > prevT($y) and .t <= $y.t) | .hunger | numbers] | max) as $peak
       | need($y; "eat"; "hunger")
         // if $peak == null then "FAIL eat: B sampled no hunger of A during the step (old observer?)"
            elif $peak <= 0.01 then "UNTESTED eat: A\u0027s hunger on B stayed <= 0.01 during the step"
            elif $y.hunger < $peak then "PASS eat: the hunger of A on B fell \($peak | r2) -> \($y.hunger | r2)"
            # The host takes a synced status through the AddStatus of the game, which refuses a rise on a copy that is
            # invincible, locked or under a no-hunger effect: the 0.5 A ate from never shows there, so neither can the
            # fall. Then the eater is the right client: its own hunger must have fallen.
            elif any($samples[]; .t > prevT($y) and .t <= $y.t and .hungerHeld != null) and $x.hunger != null and $x.hunger[0] > $peak and $x.hunger[2] < $x.hunger[0]
            then "PASS eat: the own hunger of A fell \($x.hunger[0] | r2) -> \($x.hunger[2] | r2); the copy on B takes no rise (\([$samples[] | select(.t > prevT($y) and .t <= $y.t) | .hungerHeld // empty] | unique | join(", ")))"
            else "FAIL eat: the hunger of A on B did not fall (peak \($peak | r2) in the step -> \($y.hunger | r2))" end)
    elif $x.name == "holster" then
      [seen($y)[] | from_a | select(.name == "EquipSlotRpc")] as $eq
      | ([$eq[] | select(.args[0] == -1) | .t] | min) as $stow
      | if $stow != null and any($eq[]; .args[0] >= 0 and .t > $stow) then "PASS holster: B saw A stow the item and draw it again"
        else "FAIL holster: B did not see a stow then a draw (EquipSlotRpc \([$eq[] | .args[0]]))" end
    elif $x.name == "climb" then
      (if any(seen($y)[]; (.local | not) and .name == "StartClimbRpc") then "PASS climb: B got StartClimbRpc from A"
       else "FAIL climb: B got no StartClimbRpc from A" end),
      (prevT($y) as $p
       | if any($samples[]; .t > $p and .t <= $y.t + $lag and .climbing == true) then "PASS climb: B sampled A climbing"
         else "FAIL climb: no B sample shows A climbing in the step" end)
      ,(if ($x.note // "") | test("passed over|reached by a warp") then "INFO climb: \($x.note)" else empty end)
    elif $x.name == "feed" or $x.name == "feed-held-ahead" or $x.name == "feed-bag-aside" then
      (if any(seen($y)[]; .local and .name == "GetFedItemRPC")
          and any(seen($y)[]; (.local | not) and .name == "SendFeedDataRPC")
       then "PASS \($x.name): B was fed by A (SendFeedDataRPC, GetFedItemRPC on B)"
       else "FAIL \($x.name): B missed SendFeedDataRPC from A or GetFedItemRPC on itself" end),
      (prevcp($y) as $p
       | if $y.localLastConsumed == null or $y.localHunger == null then "FAIL \($x.name): B wrote no localLastConsumed or localHunger (old observer?)"
         elif $p != null and ($y.localLastConsumed != $p.localLastConsumed or $y.localHunger < $p.localHunger)
         then "PASS \($x.name): B shows the feed itself (last consumed \($p.localLastConsumed | r2) -> \($y.localLastConsumed | r2), hunger \($p.localHunger | r2) -> \($y.localHunger | r2))"
         else "FAIL \($x.name): the own last consumed and hunger of B did not change" end),
      (if $x.name == "feed-held-ahead" and (($x.note // "") | test("kept by the host.s body 0\\.0 s"))
       then "UNTESTED feed-held-ahead: the body of B never kept the food, so this run did not test the body keep: \($x.note)"
       else empty end)
    elif $x.name == "feed-fetch-front" then
      # seen, not after: the window after this checkpoint holds feed-held-ahead, a real feed of the same food.
      (if any(seen($y)[]; .name == "SendFeedDataRPC" and .on == $x.item)
       then "FAIL feed-fetch-front: B got a feed RPC for the \($x.item) A only carried past it"
       else "PASS feed-fetch-front: B got no feed RPC for the \($x.item) A only carried past it" end)
    elif $x.name == "feed-side" then
      # A lets go of the food before this checkpoint, so its item is null there: any feed RPC in the window is this food.
      (if any(after($y)[]; .name == "SendFeedDataRPC")
       then "FAIL feed-side: B got a feed RPC (\([after($y)[] | select(.name == "SendFeedDataRPC") | .on] | unique | join(", "))) while A held food to its mouth from behind its shoulder"
       else "PASS feed-side: B got no feed RPC while A held food to its mouth from behind its shoulder" end)
    elif $x.name == "feed-refuse" then
      # A feed starts with SendFeedDataRPC on the item fed: count only those on the refused item. The window also
      # holds the end of the feed step before it (GetFedItemRPC and Consume arrive about 0.1 s after that checkpoint).
      (if any(after($y)[]; .name == "SendFeedDataRPC" and .on == $x.item)
       then "FAIL feed-refuse: B got a feed RPC for the refused \($x.item)"
       else "PASS feed-refuse: B got no feed RPC for the refused \($x.item)" end),
      # The two cases of #112 each pass with their own cue (decision "112 A"): the item itself at the mouth of B, refused
      # by the mouth dwell, or the head and shoulders of B holding it off, refused by the dwell or the near band. The
      # step of A fails on silence; this line says which case the round played.
      (if ($x.note // "") | test("case held off: ")
       then "PASS feed-refuse case: the body of B held the item off and A got the refusal (\($x.note | capture("case held off: (?<r>[a-z ]+) CantUse").r))"
       elif ($x.note // "") | test("case at the mouth: ")
       then "PASS feed-refuse case: the item rested at the mouth of B and the mouth dwell refused it"
       else empty end)
    elif $x.name == "feed-dagger-dwell" then
      # Nothing else in this window feeds (after vr.593 and the pack-off), and A drops the dagger before its checkpoint,
      # so any feed RPC here is from the dagger.
      (if any(after($y)[]; .name == "SendFeedDataRPC")
       then "FAIL feed-dagger-dwell: B got a feed RPC (\([after($y)[] | select(.name == "SendFeedDataRPC") | .on] | unique | join(", ")))"
       else "PASS feed-dagger-dwell: B got no feed RPC while A rested the dagger at its mouth" end),
      (if $y.localDead == null then "FAIL feed-dagger-dwell: B wrote no localDead (old observer? mise run build-observer)"
       elif $y.localDead then "FAIL feed-dagger-dwell: B was dead at the checkpoint after the dagger rested at its mouth"
       else "PASS feed-dagger-dwell: B stayed alive" end),
      # #224 asks for the dagger itself in the zone for the mouth dwell (HandOver.MouthDwell), not its place with the body of
      # B keeping it off.
      (if ($x.mouthDwell | not)
       then "UNTESTED feed-dagger-dwell: the dagger never rested at the mouth of B itself (\(if $x.mouthDwell == null then "A wrote no mouthDwell" else "no mouth dwell finished on it" end)): \($x.note)"
       else empty end)
    elif $x.name == "reach-deny" then
      (if any(after($y)[]; .name == "RPCA_Fall" and .local) then "FAIL reach-deny: B fell (RPCA_Fall) from a refused grip"
       else "PASS reach-deny: B was not knocked down" end)
    elif $x.name == "reach" then
      (if $y.localWeb == null or $y.localSinceGrab == null then "FAIL reach: B logged no Web or grab state (old observer?)"
       elif $y.localWeb > 0.05 then "FAIL reach: B still webbed (\($y.localWeb | r2)) after the reach from A"
       # CharacterGrabbing.Reach sets the helped client own sinceGrabFriend to 0 (:275); Web alone could be 0 untouched.
       elif $y.localSinceGrab > 5 then "FAIL reach: B was last grabbed \($y.localSinceGrab | r2) s before the checkpoint"
       else "PASS reach: the reach from A caught B \($y.localSinceGrab | r2) s before and freed it (Web \($y.localWeb | r2))" end)
    # A passed only after its safety ended the hold; B itself says whether it died (Observer.cs localDead).
    elif $x.name == "vr.586-cannibal-hold" then
      (if $y.localDead == null then "FAIL vr.586-cannibal-hold: B wrote no localDead (old observer? mise run build-observer)"
       elif $y.localDead then "FAIL vr.586-cannibal-hold: B is dead after the cannibal hold from A"
       else "PASS vr.586-cannibal-hold: B was not eaten" end)
    # The no-catch reach-out steps: B stays webbed. Never an absolute localSinceGrab, which reads the earlier reach.
    elif $x.name == "vr.421-reach-out-cone" or $x.name == "vr.422-reach-out-idle" or $x.name == "vr.423-reach-out-hands-full"
      or $x.name == "vr.425-reach-out-grace-fist" then
      (if $y.localWeb == null then "FAIL \($x.name): B logged no Web state (old observer?)"
       elif $y.localWeb > 0.05 then "PASS \($x.name): B is still webbed (\($y.localWeb | r2)), nothing caught it"
       else "FAIL \($x.name): B is no longer webbed (\($y.localWeb | r2)): something caught it" end)
    elif $x.name == "vr.424-reach-out-far" then
      (if $y.localWeb == null or $y.localSinceGrab == null then "FAIL \($x.name): B logged no Web or grab state (old observer?)"
       elif $y.localWeb > 0.05 then "FAIL \($x.name): B still webbed (\($y.localWeb | r2)) after the reach-out from A"
       elif $y.localSinceGrab > 5 then "FAIL \($x.name): B was last grabbed \($y.localSinceGrab | r2) s before the checkpoint"
       else "PASS \($x.name): the reach-out from A caught B \($y.localSinceGrab | r2) s before and freed it" end)
    elif $x.name == "vr.420-reach-out-ledge" then
      (if $y.localSinceGrab == null then "FAIL \($x.name): B logged no grab state (old observer?)"
       elif $y.localSinceGrab > 5 then "FAIL \($x.name): B was last grabbed \($y.localSinceGrab | r2) s before the checkpoint"
       else "PASS \($x.name): the reach-out over the lip caught B \($y.localSinceGrab | r2) s before" end)
    elif $x.name == "pack" then
      prevcp($y) as $p
      | (if $y.localPack == null then "FAIL pack: B logged no pack state (old observer?)"
         # A vanilla B only wears one when A asked for it (wear-pack, #94): its request line sits before the checkpoint.
         elif $p != null and $p.localPack == false
           and ([$b[] | select(.type == "request" and .t > $p.t and .t <= $y.t and .ack.do == "wear-pack" and .ack.ok)] | length) == 0
         then "FAIL pack: B wore no pack before the step and was not asked to put one on, so A held nothing"
         elif ($y.localPack | not) then "FAIL pack: B lost its pack to the grip from A"
         # seen, not after: the window after pack holds the deliberate stash of vr.330-pack-stash.
         elif any(seen($y)[]; .name == "RPCAddItemToCharacterBackpack")
         then "FAIL pack: an item went into the pack of B from a plain hold"
         else "PASS pack: B still wears its pack and nothing went in (the grip from A opens its pocket panel on A)" end)
    elif $x.name == "vr.330-pack-stash" then
      (if any(seen($y)[]; .name == "RPCAddItemToCharacterBackpack")
       then "PASS vr.330-pack-stash: B got RPCAddItemToCharacterBackpack, the item A let go over a pocket of its panel went into its pack"
       else "FAIL vr.330-pack-stash: B got no RPCAddItemToCharacterBackpack from the put of A through the panel" end),
      pack_reach_fed($x; $y)
    elif $x.name == "vr.434-point-friend-pack" then
      (if any(seen($y)[]; .name == "RPCAddItemToCharacterBackpack")
       then "PASS vr.434-point-friend-pack: B got RPCAddItemToCharacterBackpack, the item A took out by pointing went back into its pack"
       else "FAIL vr.434-point-friend-pack: B got no RPCAddItemToCharacterBackpack from the put back of A on the pointed panel" end),
      pack_reach_fed($x; $y)
    # The pack carry (#257). Held: the take-off is the held pack of the game (EquipSlotRpc 3), the drop in front the
    # DropItemRpc of slot 3 of the game, the ground grip a RequestPickup (only the master gets it, so only a hosting B sees it), into the hand
    # again (EquipSlotRpc 3) and on the back (EquipSlotRpc -1), in that order.
    elif $x.name == "vr.592-mp-pack-carry" then
      seen($y) as $r
      | ([$r[] | from_a | select(.name == "EquipSlotRpc" and .args[0] == 3) | .t] | min) as $t1
      | (if $t1 == null then null else [$r[] | from_a | select(.name == "DropItemRpc" and .args[1] == 3 and .t >= $t1) | .t] | min end) as $t2
      | (if $t2 == null then null
         elif ($x.aHosts // false) then $t2
         else [$r[] | select(.name == "RequestPickup" and (if $x.packItem != null then .on == $x.packItem else (.on // "") | test("Backpack") end) and .t >= $t2) | .t] | min end) as $t3
      | (if $t3 == null then null else [$r[] | from_a | select(.name == "EquipSlotRpc" and .args[0] == 3 and .t > $t2 and .t >= $t3) | .t] | min end) as $t4
      | (if $t4 == null then null else [$r[] | from_a | select(.name == "EquipSlotRpc" and .args[0] == -1 and .t >= $t4) | .t] | min end) as $t5
      | if $t1 == null then "FAIL vr.592-mp-pack-carry: B saw no EquipSlotRpc 3 from A (the take-off into the hand)"
        elif $t2 == null then "FAIL vr.592-mp-pack-carry: B saw no DropItemRpc of slot 3 from A after the take-off"
        elif $t3 == null then "FAIL vr.592-mp-pack-carry: B got no RequestPickup on a Backpack after the drop"
        elif $t4 == null then "FAIL vr.592-mp-pack-carry: B saw no EquipSlotRpc 3 from A after the ground grip"
        elif $t5 == null then "FAIL vr.592-mp-pack-carry: B saw no EquipSlotRpc -1 from A (the pack put on) after the pickup"
        else "PASS vr.592-mp-pack-carry: B saw the take-off, the drop, \(if ($x.aHosts // false) then "(A hosts: its own pickup)" else "the pickup" end), the pack into the hand and back on, in that order" end
    # Worn: the take-off beside an item sends nothing; the put is the stash of the game (RPCAddItemToCharacterBackpack, then
    # its own EquipSlot(None), CharacterBackpackHandler.cs:133), then the switch to Held (EquipSlotRpc 3) within 2.5 s of the
    # laser of A leaving the panel (laserOff; the put on an older A build); nothing dropped. windowStart is the clock of A after
    # the setup equips.
    elif $x.name == "vr.593-mp-pack-two-held" then
      seen($y) as $r
      | ($x.windowStart // prevT($y)) as $w0
      | ([$r[] | select(.name == "RPCAddItemToCharacterBackpack" and .t >= $w0) | .t] | min) as $put
      | (if $x.laserOff != null then [$x.laserOff, $put] | max else $put end) as $off
      | (if $x.laserOff != null then "the laser left the panel" else "the put" end) as $offName
      | (if $put == null then "FAIL vr.593-mp-pack-two-held: B got no RPCAddItemToCharacterBackpack from the put of A"
         else
           ([$r[] | from_a | select(.name == "EquipSlotRpc" and .t >= $w0 and .t < $put)] | length) as $early
           | ([$r[] | from_a | select(.name == "EquipSlotRpc" and .args[0] == -1 and .t >= $put) | .t] | min) as $none
           | (if $none == null then null else [$r[] | from_a | select(.name == "EquipSlotRpc" and .args[0] == 3 and .t >= $none) | .t] | min end) as $held
           | ([$r[] | from_a | select((.name == "DropItemRpc" or .name == "DropItemFromSlotRPC") and .t >= $w0)] | length) as $drops
           | if $early > 0 then "FAIL vr.593-mp-pack-two-held: A sent \($early) EquipSlotRpc before the put, the Worn take-off must send none"
             elif $none == null then "FAIL vr.593-mp-pack-two-held: B saw no EquipSlotRpc -1 after the put (the own EquipSlot(None) of the stash)"
             elif $held == null then "FAIL vr.593-mp-pack-two-held: B saw no EquipSlotRpc 3 after the put (the switch to Held)"
             elif $held - $off > 2.5 + $lag then "FAIL vr.593-mp-pack-two-held: the switch to Held came \(($held - $off) | r2) s after \($offName) (most 2.5)"
             elif $drops > 0 then "FAIL vr.593-mp-pack-two-held: B saw \($drops) drop(s) from A in the Worn carry"
             else "PASS vr.593-mp-pack-two-held: nothing sent on the Worn take-off, then the put, its EquipSlot(None) and Held \(($held - $off) | r2) s after \($offName), nothing dropped" end
         end),
      (if $x.packHandWorn == null then "FAIL vr.593 pose byte: A wrote no packHandWorn (older A build?)"
       elif $x.packHandWorn != 0 and $x.packHandHeld == 0 then "PASS vr.593 pose byte: A sent packHand \($x.packHandWorn) while Worn and 0 once Held"
       else "FAIL vr.593 pose byte: A sent packHand \($x.packHandWorn) while Worn and \($x.packHandHeld) once Held" end),
      # --modded-b: the pack hand B decoded (AvatarPose.PackHand, which PackPeerView reads) in its samples of the Worn
      # window, padded by the pose delay at both ends, and 0 at its checkpoint once A is Held.
      (if ($modded | not) then empty
       elif $x.wornFrom == null or $x.wornTo == null then "FAIL vr.593 decoded pack hand: A wrote no Worn window (older A build?)"
       elif $y.packHand == null then "FAIL vr.593 decoded pack hand: B wrote no packHand (old observer? mise run build-observer)"
       else ([$samples[] | select(.t >= $x.wornFrom + $poseDelay and .t <= $x.wornTo) | .packHand]) as $worn
         | if $worn == [] then "FAIL vr.593 decoded pack hand: B took no sample in the Worn window (\(($x.wornTo - $x.wornFrom) | r2) s)"
           elif any($worn[]; . != $x.packHandWorn) then "FAIL vr.593 decoded pack hand: B read \($worn | unique | map(tostring) | join(", ")) in the Worn window, A sent \($x.packHandWorn)"
           elif $y.packHand != 0 then "FAIL vr.593 decoded pack hand: B read \($y.packHand) at the checkpoint, after the switch to Held (want 0)"
           else "PASS vr.593 decoded pack hand: B read \($x.packHandWorn) in all \($worn | length) samples of the Worn window and 0 once Held" end
       end)
    # The order of the belt is local to A (#444): an item put in another place and drawn again is two EquipSlotRpc to B, stowed
    # and drawn from the slot it always had, and no inventory is written. The window runs on the clock of A, past the pickup.
    elif $x.name == "vr.673-mp-belt-order" then
      (if $x.windowStart == null or $x.windowEnd == null or $x.gameSlot == null then "FAIL vr.673-mp-belt-order: A wrote no window or slot"
       elif $sum.inventoryRpcs == null then "FAIL vr.673-mp-belt-order: B does not watch the inventory RPCs (old observer? mise run build-observer)"
       else
         [$rpcs[] | from_a | select(.t >= $x.windowStart and .t <= $x.windowEnd + $lag)] as $r
         | [$r[] | select(.name != "EquipSlotRpc") | .name] as $other
         | [$r[] | select(.name == "EquipSlotRpc") | .args[0]] as $eq
         | if $other != [] then "FAIL vr.673-mp-belt-order: B got \($other | join(", ")) from A in the window, want EquipSlotRpc alone"
           elif $eq != [-1, $x.gameSlot] then "FAIL vr.673-mp-belt-order: B saw EquipSlotRpc \($eq) from A, want \([-1, $x.gameSlot])"
           else "PASS vr.673-mp-belt-order: B saw A stow the item and draw it from slot \($x.gameSlot) again, and nothing else (belt \($x.belt // "?"))" end
       end)
    elif $x.name == "kick-mode" then
      (if any(seen($y)[]; .name == "RPCA_Fall" and .local) then "PASS kick-mode: the shove knocked B down"
       else "FAIL kick-mode: B logged no RPCA_Fall from the shove" end),
      (need($y; "kick-mode"; "localFell")
       // if $y.localFell then "PASS kick-mode: the own character of B fell" else "FAIL kick-mode: the own character of B never fell" end)
    elif $x.name == "carry" then
      ([seen($y)[] | from_a | select(.name == "RPCA_StartCarry") | .t] | min) as $lift
      | ([seen($y)[] | from_a | select(.name == "RPCA_Drop") | .t] | max) as $down
      | if $lift == null or $down == null then "FAIL carry: B missed RPCA_StartCarry or RPCA_Drop from A"
        # MP run 13: lift and drop 1 ms apart, so B was never carried (B woke 3 s after passing out and the game
        # dropped it, CharacterCarrying.Update :29-31). A carries for 2 s (MpCarryHold) before the put-down.
        elif any(seen($y)[]; .local and .name == "RPCA_UnPassOut" and .t >= $lift and .t <= $down)
        then "FAIL carry: B woke (RPCA_UnPassOut) while carried"
        elif $down - $lift < 1.5 then "FAIL carry: A put B down \(($down - $lift) | r2) s after lifting"
        else "PASS carry: B saw A lift it and put it down \(($down - $lift) | r2) s later" end,
      # The copy of A on B carries B between the lift and the put-down.
      (if $lift == null or $down == null then empty
       elif any($samples[]; .t >= $lift and .t <= $down and .carrying == true) then "PASS carry: B sampled A carrying"
       else "FAIL carry: no B sample shows A carrying between the lift and the put-down" end)
    # #407: a hand at the pack of a passed-out B is the lift, not the pack: B is carried, nothing goes into its pack, and
    # it keeps it.
    elif $x.name == "carry-pack" then
      (if any(seen($y)[] | from_a; .name == "RPCA_StartCarry") then "PASS carry-pack: B saw A lift it while it wore its pack"
       else "FAIL carry-pack: B got no RPCA_StartCarry from A, so the grip at its pack did not lift it" end),
      (if any(seen($y)[]; .name == "RPCAddItemToCharacterBackpack") then "FAIL carry-pack: an item went into the pack of B during the lift"
       else "PASS carry-pack: nothing went into the pack of B" end),
      (if $y.localPack == null then "FAIL carry-pack: B logged no pack state (old observer?)"
       elif ($y.localPack | not) then "FAIL carry-pack: B lost its pack to the lift"
       else "PASS carry-pack: B still wears its pack" end)
    elif $x.name == "pal-jump" then
      (if any(seen($y)[]; .name == "JumpRpc" and .local and .args[0] == true) then "PASS pal-jump: B was boosted (JumpRpc isPalJump)"
       else "FAIL pal-jump: B logged no pal-jump JumpRpc" end),
      # A boost that comes back only now and then must not hide behind the retry.
      (if ($x.note // "" | contains("; jump 1:")) then "INFO pal-jump: the first jump boosted nobody: \($x.note)" else empty end),
      (need($y; "pal-jump"; "localPalJumped")
       // if $y.localPalJumped then "PASS pal-jump: the own character of B was pal-jumped" else "FAIL pal-jump: the own character of B was never pal-jumped" end)
    elif $x.name == "campfire-far" then
      (if any(after($y)[]; .name == "Light_Rpc") then "FAIL campfire-far: B saw Light_Rpc with the host away"
       else "PASS campfire-far: the fire stayed unlit on B" end)
    elif $x.name == "spectate" then
      (if $y.fullyPassedOut == true then "PASS spectate: B sees A passed out"
       else "FAIL spectate: B does not see A passed out" end)
    elif $x.name == "scene-button" then
      (if any(after($y)[]; .name == "RPCA_Trigger") then "FAIL scene-button: B saw RPCA_Trigger from a refused press"
       else "PASS scene-button: no trigger reached B" end)
    else empty end;
# The stance judges over the peer windows of A (vr.306, vr.316) and the idle B sees (vr.314), one line per window and
# word, whatever the own result of the step: the copy samples of B ("copy", every frame inside a window), its gait episodes
# ("copy-run", runs of non-zero movementInput) and the window fields and trace of A ([Unix, bend, hip x, hip z, torso-hip x,
# torso-hip z, chest pitch]; pushIx: the index of each stance push of A in its walk, 1 for the first push of a walk; slid: per push,
# whether it reached peers as a slide with no move bits, #50).
def words($s): $s | split(" ") | map(select(. != ""));
def verdict($w; $ok; $v):
  if (words($recordOnly) | index($w)) == null and (words($asserting) | index($w)) != null
  then "\(if $ok then "PASS" else "FAIL" end) \($w) \($v)"
  else "RECORD \($w) \($v)" end;
# A level [x, z] against a world [x, y, z].
def lvl($a; $h): (($a[0] - $h[0]) * ($a[0] - $h[0]) + ($a[1] - $h[2]) * ($a[1] - $h[2])) | sqrt;
# The trace value of A, $i at Unix $t, linear between samples; null outside the trace.
def at($tr; $t; $i):
  ([$tr[] | select(.[0] <= $t)] | last) as $p | ([$tr[] | select(.[0] >= $t)] | first) as $q
  | if $p == null or $q == null then null
    elif $q[0] == $p[0] then $p[$i]
    else $p[$i] + ($q[$i] - $p[$i]) * ($t - $p[0]) / ($q[0] - $p[0]) end;
def maxor($d): if length == 0 then $d else max end;
# [time, error] pairs: the longest (s) the error stays past $lim. A copy is off when a person can see it: the spikes of a
# lean ending last 0.03 s (b66), the faults of b60 and b62 whole seconds.
def over($lim): reduce .[] as $x ({s: null, m: 0};
  if $x[1] > $lim then (.s // $x[0]) as $s | {s: $s, m: ([.m, $x[0] - $s] | max)} else .s = null end) | .m;
# The trace points of A a copy at Unix $t may be showing: every one over the last $poseLag s, and the values at both ends.
def recent($tr; $t): [[$t - $poseLag, at($tr; $t - $poseLag; 1), null, null, at($tr; $t - $poseLag; 4), at($tr; $t - $poseLag; 5)],
    ($tr[] | select(.[0] > $t - $poseLag and .[0] < $t)), [$t, at($tr; $t; 1), null, null, at($tr; $t; 4), at($tr; $t; 5)]]
  | if any(.[]; .[1] == null) then [] else . end;
# Gait episodes I8 expects per window (design I8): [least, most]; null where another rule judges.
def i8range($n):
  if $n == "lean-0.3" then [1, 1] elif $n == "look-down" then [2, 2] elif $n == "room-walk" then [1, 2]
  elif $n == "stick-walk" or $n == "push-response" then null else [0, 0] end;
def peers:
  ($b | map(select(.type == "copy"))) as $copies
  | ($b | map(select(.type == "copy-run"))) as $runs
  | ($a[] | select(.windows != null) | . as $x | $x.windows[] | . as $w
    # B samples on for about a second after A closed the window and went on to its next move: only what A did inside the
    # window, as far as the sync delay carries it, is judged (b62 read a walk back as a second gait episode and the hip of
    # a copy already leaving as 0.4 m off).
    | (if $w.n == "push-response" then 1e18 else $w.to + $syncDelay end) as $until
    | [$copies[] | select(.step == $x.name and .w == $w.n and .t <= $until)] as $S
    | [$runs[] | select(.step == $x.name and .w == $w.n and .t0 <= $until)] as $R
    | "\($x.name) \($w.n)" as $at
    | ($R | map(.travel | r2)) as $rt
    # A push that slid sends no move bits, so B sees no gait episode for it (#50). Read only beside a pushIx of the same
    # length; an older A sends no slid and keeps the fixed counts.
    | (["lean-0.3", "look-down", "room-walk"] | index($w.n) != null) as $stance
    | (if $stance and ($w.slid | type) == "array" and ($w.pushIx | type) == "array" and ($w.slid | length) == ($w.pushIx | length)
       then $w.slid else null end) as $slid
    | if $S == [] then "FAIL \($at): B logged no copy samples in the window (old observer, or the window request missed?)"
      else
        ($S | last) as $end
        # I8: gait episodes per window, and the hip of the copy on that of A once at rest.
        | ((if $slid == null then i8range($w.n) else ($slid | map(select(not)) | length) as $s | [$s, $s] end) as $want
           | lvl($w.hip1; $end.hip) as $off
           | ([$S[] | flat(.hip; $S[0].hip)] | maxor(0)) as $most
           # The copy stays on A, and A on its feet: the lean takes the hip of A itself back by up to 0.06 m (b62: 0.04 to
           # 0.055), and a body that creeps on past that fails as it did.
           | ($w.tr[0] as $t0 | [$w.tr[] | [.[2] - $t0[2], .[3] - $t0[3]] | (.[0] * .[0] + .[1] * .[1]) | sqrt] | maxor(0)) as $own
           | if $w.n == "push-response" then empty
             elif $want == null then
               ([$R[] | select(.t1 > $w.stick[1] + $syncDelay + 0.5)] | length) as $late
               | verdict("I8"; ($R | length) >= 1 and $late == 0 and $off <= 0.1;
                   "\($at): \($R | length) gait episode(s), \($late) running past the stick by more than 0.5 s (want 1 or more, none after); copy hip \($off | r2) m off A at rest (limit 0.1)")
             else
               verdict("I8"; ($R | length) >= $want[0] and ($R | length) <= $want[1] and $off <= 0.1
                             and ($w.n != "lean-0.1" or $most <= ([$own, 0.06] | min) + 0.02);
                 "\($at): \($R | length) gait episode(s) (want \(if $want[0] == $want[1] then $want[0] else "\($want[0]) or \($want[1])" end)\(if $slid != null then ", the non-slid pushes of A" elif $stance then ", fixed count: A sent no slid" else "" end)); copy hip \($off | r2) m off A at rest (limit 0.1)\(if $w.n == "lean-0.1" then "; hip moved \($most | r2) m, A itself \($own | r2) m (limit 0.02 more than that, at most 0.08)" else "" end)")
             end),
          # I7 on B: the first gait episode of each walk (where pushIx of A is 1) moves the hip of the copy 0.12 m; a follow-up
          # push is not held to it. Without a pushIx matching the episodes of B, the first episode is judged. With slid, only
          # the stepped pushes have episodes: their pushIx entries are matched instead, and a window whose first pushes all
          # slid has no I7B.
          (if $stance then
             (if $slid == null then $w.pushIx // null else [range(0; $slid | length) | select($slid[.] | not) | $w.pushIx[.]] end) as $ix
             | ($ix != null and ($ix | length) == ($R | length)) as $matched
             | (if $matched then [range(0; $R | length) | select($ix[.] == 1) | $R[.]] else $R[:1] end) as $first
             | if $slid != null and ($ix | index(1)) == null then empty
               else verdict("I7B"; all($first[]; .travel >= 0.12);
                 "\($at): \($R | length) gait episode(s), \(($R | length) - ($first | length)) follow-up(s); first-push episodes moved the hip of the copy \($first | map(.travel | r2)) m (each at least 0.12), all \($rt)\(if $matched then "" else "; push indices of A missing or not matching the episodes of B, first episode judged" end)")
               end
           else empty end),
          # #50: how far and how fast the copy slid, for judging whether a slid push reads as one on B.
          (if $slid != null and any($slid[]; .) then
             ([$S[] | flat(.hip; $S[0].hip)] | maxor(0)) as $most
             | ([range(1; $S | length) as $i | ($S[$i].t - $S[$i - 1].t) as $dt | select($dt > 0)
                 | flat($S[$i].hip; $S[$i - 1].hip) / $dt] | maxor(0)) as $speed
             | verdict("slide"; true; "\($at): \($slid | map(select(.)) | length) of \($slid | length) push(es) slid; copy hip moved at most \($most | r2) m from the window start, peak level speed \($speed | r2) m/s")
           else empty end),
          (if ["snaps", "snap-item"] | index($w.n) then verdict("gait-snap"; ($R | length) == 0; "\($at): \($R | length) gait episode(s) (want 0)")
           elif $w.n == "held-turn" then verdict("gait-held-turn"; ($R | length) == 0; "\($at): \($R | length) gait episode(s) (want 0)")
           else empty end),
          # A vanilla B through each whole glance: no gait episode, the hip of the copy on that of A, time-aligned. The body
          # of A stays put, but the game turns its copy the whole 70 degrees of the look, and the hip stands up to 0.041 m
          # off the axis of that turn: 0.047 m of swing on the 0.02 m the copy rests off A (21 glances of 7 rounds,
          # back each time the look is). A pushed step moves it 0.12 m or more (I7B).
          (if $x.name == "vr.306-glance-peer" and ($modded | not) then
             ([$S[] | . as $s | at($w.tr; $s.t - $syncDelay; 2) as $hx | at($w.tr; $s.t - $syncDelay; 3) as $hz
               | if $hx == null or $hz == null then empty else lvl([$hx, $hz]; $s.hip) end]) as $d
             | if $d == [] then verdict("vr.306-vanilla"; false; "\($at): no copy sample inside the trace of A")
               else verdict("vr.306-vanilla"; ($R | length) == 0 and ($d | max) <= 0.07;
                 "\($at): \($R | length) gait episode(s), copy hip at most \($d | max * 1000 | round / 1000) m off A time-aligned over \($d | length) samples (want 0, 0.07)") end
           else empty end),
          # A modded B: the target bend of the copy on that of A (I14), and its torso (I8-torso). The bend of A itself turns at
          # up to 200 deg/s, so no single delay lines the two up to 2 degrees: the copy must stand within the limit of
          # what A did over the last POSE_LAG seconds. A lean only one of the two holds still fails.
          (if $modded and $w.n != "push-response" then
             ([$S[] | select(.bend != null) | . as $s | recent($w.tr; $s.t) | map(.[1])
               | if . == [] then empty else [$s.t, ([0, $s.bend - max, min - $s.bend] | max)] end]) as $et | ($et | map(.[1])) as $e | ($et | over(2)) as $for
             | (if ($w.n | startswith("glance")) then "I14-glance" elif $w.n == "look-down" then "I14-lookdown" else "I14" end) as $word
             | if $e == [] then verdict($word; false; "\($at): no bend sample inside the trace of A")
               else verdict($word; $for <= 0.1; "\($at): the copy bent at most \($e | max | r2) deg off A over \($e | length) samples, past 2 deg for at most \($for | r2) s on end (limit 0.1)") end
           else empty end),
          # The torso limit: healthy copies read 0.027 to 0.034 m at the worst tenth in six b66 rounds, old and new build alike, so
          # 0.03 was red by chance. 0.045 flags the same windows of the b60, b62 and b64 rounds, whose copies did not lean.
          (if $modded and $w.n != "push-response" then
             ([$S[] | select(.torso != null and (["lean-0.1", "lean-0.3"] | index($w.n)))
               | . as $s | recent($w.tr; $s.t) | map(lvl([.[4], .[5]]; $s.torso))
               | if . == [] then empty else [$s.t, min] end]) as $ht | ($ht | map(.[1])) as $held | ($ht | over(0.045)) as $for
             | ($w.tr | last) as $ar
             | (if $end.torso == null or $ar == null then null else lvl([$ar[4], $ar[5]]; $end.torso) end) as $rest
             | if $rest == null and $held == [] then verdict("I8-torso"; false; "\($at): no torso sample")
               else verdict("I8-torso"; $for <= 0.1 and ($rest // 0) <= 0.045;
                 "\($at): the torso offset of the copy \($rest | r2) m off that of A at rest\(if $held == [] then "" else ", at most \($held | max | r2) m through the lean, past 0.045 m for at most \($for | r2) s on end (limit 0.1 s)" end) (limit 0.045)") end
           else empty end),
          # The flat modded observer watching A look down (F5): no back bend, a level chest, the head pitched 40 deg.
          (if $modded and $w.n == "look-down" and $w.hold != null then
             [$S[] | select(.t - $poseDelay >= $w.hold[0] and .t - $poseDelay <= $w.hold[1] and .torso != null)] as $h
             | if $h == [] then verdict("vr.316-lookdown-modded"; false; "\($at): no copy sample in the held -60")
               else ([$h[] | (.torso[0] * (.yaw * 3.14159265 / 180 | sin) + .torso[2] * (.yaw * 3.14159265 / 180 | cos))] | min) as $back
                 | ([$h[] | .chest | fabs] | max) as $chest | ([$h[] | .headPitch] | min) as $pitch
                 # The copy holds its chest as A holds its own, whose idle on a slope alone can pitch it 9 degrees. An older
                 # A traced no chest: then the copy is held to 10 degrees, as before.
                 | ([$w.tr[] | select(.[0] >= $w.hold[0] and .[0] <= $w.hold[1]) | .[6] // empty]) as $own
                 | (if $own == [] then null else [$h[] | .chest | [0, . - ($own | max), ($own | min) - .] | max] | max end) as $off
                 | verdict("vr.316-lookdown-modded"; $back >= -0.03 and (if $off == null then $chest <= 10 else $off <= 3 and $chest <= 15 end) and $pitch >= 40;
                     "\($at): torso \($back | r2) m along the facing (at least -0.03), chest pitched \($chest | r2) deg (\(if $off == null then "at most 10" else "\($off | r2) off the own chest of A, at most 3, and at most 15 itself" end)), head pitched \($pitch | r2) deg down (at least 40)") end
           else empty end),
          # I10 of A in the contact windows: view and body together, no push, no hold.
          (if $w.n == "walk-into" or $w.n == "stand-on" then
             verdict("I10:\($w.n)"; $w.asked != false and $w.touched != false and $w.viewGap <= 0.05 and $w.pushes == 0 and ($w.held | not);
               "\($at): view travel \($w.viewGap | r2) m off that of the body (body \($w.bodyTravel | r2) m; limit 0.05), \($w.pushes) push(es), hold armed \($w.held)\(if $w.asked == false then ", B refused the request" elif $w.touched == false then ", no contact seen on A" else "" end)")
           else empty end),
          # The MP half of vr.313: per push, the travel of the copy and its gait episode.
          (if $w.n == "push-response" then
             ($w.pushes // [])[] as $p
             | ([$R[] | select(.t0 >= $p[0] and .t0 <= $p[0] + 1)] | first) as $run
             | (if $run == null then [$p[0] + $syncDelay, $p[0] + $syncDelay + $p[2]] else [$run.t0, $run.t1] end) as $span
             | ([$S[] | select(.t >= $span[0])] | first) as $s0
             | ([$S[] | select(.t >= $span[1])] | first) as $s1
             | ([$S[] | select(.t >= $span[1] + 1.5)] | first) as $s2
             | verdict("vr.313-copy"; true;
                 "\($at) push \($p[1]) for \($p[2]) s: copy hip \(if $s0 == null or $s1 == null then "missing" else flat($s1.hip; $s0.hip) | r2 end) m at its end, \(if $s0 == null or $s2 == null then "missing" else flat($s2.hip; $s0.hip) | r2 end) m 1.5 s later; gait episode \(if $run == null then "none" else "\(($run.t1 - $run.t0) | r2) s" end); A itself \($p[3] | r2) / \($p[4] | r2) m")
           else empty end)
      end),
  # vr.509b (#295 gap 4): the held item of the copy of A stays out of the test prop of B. A modded B guards the copy;
  # a vanilla B only shows the sync of the game, so it records.
  ($a[] | select(.name == "vr.509b-mp-free-item-prop" and .windows != null) | . as $x | $x.windows[]
   | select(.n == "prop-snap" or .n == "prop-carry") | . as $w
   | ([$b[] | select(.type == "copy-window" and .step == $x.name and .w == $w.n)] | last) as $cw
   | "\($x.name) \($w.n)" as $at
   | if ($modded | not) then "RECORD vr.509b-peer-prop \($at): the item centre at most \($cw.propInMax | r2) m inside the prop (vanilla B)"
     elif $cw == null or $cw.propInMax == null then verdict("vr.509b-peer-prop"; false; "\($at): no propIn (old observer?)")
     else verdict("vr.509b-peer-prop"; $cw.propInMax <= 0.02; "\($at): the item centre at most \($cw.propInMax | r2) m inside the prop (limit 0.02)") end),
  # B sees the idle A plays (vr.314 on an MP run).
  ($a[] | select(.name == "vr.314-idle-eyes" and .idle != null) | . as $x | $bcp[$x.name] as $y
   | if $y == null or $y.idle == null then verdict("vr.314-peer-idle"; false; "B logged no idle for the copy of A (old observer?)")
     else verdict("vr.314-peer-idle"; $y.idle == $x.idle; "the copy of A on B plays idle \($y.idle), A plays \($x.idle)") end);
  [
    (if ($b | any(.type == "join")) then "PASS B saw A join"
     else "FAIL B never saw a remote player join" end),
    (if $join == null then "FAIL A wrote no join checkpoint"
     elif $join.versionOk and $join.inLobby and $join.masterIsHost then
       "PASS A version check: lobby \($join.lobbyVersion) = local \($join.localVersion), in lobby, master is host"
     else "FAIL A join: versionOk=\($join.versionOk) inLobby=\($join.inLobby) masterIsHost=\($join.masterIsHost) (\($join.note))" end),
    ([$a[] | .name] as $names | [expected[] | select(. as $e | $names | index($e) | not)] as $missing
     | if $missing == [] then "PASS A wrote every checkpoint"
       else "FAIL A wrote no checkpoint for: \($missing | join(", "))" end),
    ($a[] | . as $x | $bcp[$x.name] as $y |
      if $x.status == "skip" and (naok | index($x.name)) then "N/A \($x.name): \($x.note)"
      elif $x.status == "skip" and $x.name == "board" then
        "SKIP board: \($x.note)", boardScene($x; $y), (if $y == null or ($y.remotePresent | not) or $y.t - $x.t > $hold then empty else placed($x; $y) end)
      elif $x.status == "skip" then "SKIP \($x.name): \($x.note)"
      elif $x.status != "pass" then "FAIL \($x.name): A step failed: \($x.note)"
      elif $y == null then "FAIL \($x.name): B logged no checkpoint"
      elif ($y.remotePresent | not) then "FAIL \($x.name): B saw no remote player"
      elif $y.t - $x.t > $hold then "FAIL \($x.name): B answered \(($y.t - $x.t) | r2) s late, after A moved on"
      else
        placed($x; $y),
        (if $x.landing == null then empty
         elif ($y.groundItems // []) == [] then "FAIL \($x.name) landing: B sees no item \($x.itemId) on the ground"
         else ([$y.groundItems[] | dist(.; $x.landing)] | min) as $d
           | "\(if $d <= $land then "PASS" else "FAIL" end) \($x.name) landing: nearest item \($d | r2) m from where A saw it" end),
        step($x; $y)
      end),
    # Emotes A played outside its emote step (a hand pose read as a gesture, #146): no other step plays one on purpose,
    # and every peer sees it, so each step with one FAILs, in run order.
    ($bcp["emote"] as $e
     | (if $e == null then [] else [seen($e)[] | .t] end) as $mine
     | [$rpcs[] | select((.local | not) and .name == "RPCA_PlayRemove" and (.t as $t | $mine | index($t) | not))
        | .t as $t
        | {emote: (.args[0].s // "?"), step: ([$bcps[] | select(.t >= $t) | .name] | first // "after the last checkpoint"), t: $t}]
     | group_by(.step) | sort_by(map(.t) | min)[]
     | "FAIL \(.[0].step): B saw A play \(map(.emote) | join(", ")) outside the emote step, and every peer sees it"),
    # The pictures B took: one of every checkpoint it answered, one for every shot request A wrote in this run.
    (if ($haveBShots | not) then "FAIL no b-shots.jsonl (old observer?)"
     else
       ([$bcps[] | .name as $n
         | if any($bshots[]; .step == $n and .tag == "checkpoint" and .view == "peer" and .error == null) then empty
           else $n end]) as $unshot
       | (if $unshot == [] then "PASS B shot every checkpoint it answered (\($bcps | length))"
          else "FAIL B has no peer shot of: \($unshot | join(", "))" end),
       ((([$b[] | select(.type == "lobby") | .t] | first) // 0) as $lobbyT
        | $req[] | select(.do == "shot" and .t >= $lobbyT) | . as $r
        | ([$bshots[] | select(.request == $r.id and .view == "peer")] | first) as $l
        | if $l == null then "FAIL shot request \($r.id) (\($r.step)/\($r.tag)): B wrote no shot"
          elif $l.error != null then "FAIL shot request \($r.id) (\($r.step)/\($r.tag)): \($l.error)"
          elif ($l.lag // 0) > 0.5 then "PASS shot request \($r.id) (\($r.step)/\($r.tag)): \($l.file), weak: lag \($l.lag | r2) s"
          else "PASS shot request \($r.id) (\($r.step)/\($r.tag)): \($l.file), lag \($l.lag // 0 | r2) s" end)
     end),
    # #339: a witness picture of A that its manifest calls clear, held against where the copy of B on A stood when A
    # took it (the friends of the manifest, the torso of each other player, and face, the head bone of A): the head or chest of
    # B hides more than a sliver of the face when it comes nearer to the line from the camera to the middle of the head of
    # A than 0.38 m plus 0.266 m for each share of the way it stands from the camera. The camera chooser of A holds its
    # views to the same line from the same points (WitnessSight.ColumnCovers). A manifest without them (an older build) is
    # held against where B says it stood, which measures how far the copy lags as well.
    ([$ashots[] | select(.tag == "checkpoint" and (.view == "side" or .view == "front") and .occluded == false) | . as $l
      | ($a | map(select(.name == $l.step)) | first) as $x | $bcp[$l.step] as $y
      | ($l.friends != null) as $drawn
      | (if $drawn then $l.friends else [$y.localPos] end) as $torsos
      | ($l.face // $x.head) as $head
      # A lying down holds its face elsewhere than over its head bone.
      | select($head != null and $l.cam.pos != null and ($y.fullyPassedOut | not)
          and ($drawn
            # By the own record of B only: a skipped step may have had B on its way elsewhere (b66: its warp in vr.420), and B on
            # the move was elsewhere 0.15 s before, when A took the picture (b66, vr.420: sliding off the head of A).
            or ($y.localPos != null and $x.status != "skip" and ($y.localSpeed // 0) <= 0.5)))
      | [$head[0], $head[1] + 0.317, $head[2]] as $face
      # From more than 110 degrees round, the picture shows no face to cover (b66: carry, with B on the back of A).
      | select($x.look == null or (($x.look[0] * 3.14159265 / 180) as $yaw
          | [$l.cam.pos[0] - $face[0], $l.cam.pos[2] - $face[2]] as $off
          | $off[0] * ($yaw | sin) + $off[1] * ($yaw | cos) > -0.35 * ($off | map(. * .) | add | sqrt)))
      | [range(0; 3) | $face[.] - $l.cam.pos[.]] as $line | ($line | map(. * .) | add) as $len
      | ([$torsos[] as $t | range(0; 5) | . * 0.15 as $up | [$t[0], $t[1] + $up, $t[2]] as $p
          | ([range(0; 3) | ($p[.] - $l.cam.pos[.]) * $line[.]] | add / $len) as $u | select($u > 0.1 and $u < 0.95)
          | dist($p; [range(0; 3) | $l.cam.pos[.] + $line[.] * $u]) - 0.38 - 0.266 * $u] | min) as $off
      | {file: $l.file, off: $off, drawn: $drawn}]) as $clear
    | ($clear | map(select(.off != null and .off < -0.02))) as $hidden
    | ($clear | map(select(.drawn | not)) | length) as $byRecord
    | (if $byRecord == 0 then "" else "; \($byRecord) of the \($clear | length) judged by where B says it stood (manifest without friends)" end) as $how
    | (if $clear == [] then "UNTESTED witness: A wrote no clear witness picture at a checkpoint B answered"
       elif $hidden == [] then "PASS witness: B stands before the face of A in none of the \($clear | length) pictures called clear\($how)"
       else "FAIL witness: called clear with B before the face of A: \($hidden | map("\(.file) (\(-.off | r2) m too near the line\(if .drawn then "" else ", by the record of B" end))") | join(", "))\($how)" end),
    ([$a[] | select(.status == "skip") | .name] as $sk
     | if $sk == [] then empty else "INFO \($sk | length) of \($a | length) checkpoints skipped: \($sk | join(", "))" end),
    (if $sum.saveSame == null then "FAIL B logged no quicksave fingerprints (observer without the progress guard?)"
     elif $sum.saveSame then "PASS B quicksave unchanged: \($sum.saveEnd)"
     else "FAIL B quicksave changed: \($sum.saveStart) -> \($sum.saveEnd)" end),
    (if ($sum.joinRaces // 0) > 0 then "INFO B logged \($sum.joinRaces) FormatException(s) from RunManager.GetRunId, the own race of the game on a join" else empty end),
    (if $sum.exceptions == 0 then "PASS B logged no exceptions"
     else "FAIL B logged \($sum.exceptions) exception(s): \($sum.firstExceptions | map(.e) | join(" | "))" end),
    (if $sum.unknownEventErrors == 0 then "PASS B logged no unknown-event errors"
     else "FAIL B logged \($sum.unknownEventErrors) unknown-event error(s)" end),
    (if $modded then moddedb
     else
       (if $sum.event151 == 0 then "PASS B received no event 151" else "FAIL B received event 151 \($sum.event151) time(s)" end),
       (if $sum.ride == null then "FAIL b-summary.json has no ride count (old observer? mise run build-observer)"
        elif ($sum.ride.updates // 0) == 0 then "PASS B received no pose ride"
        else "FAIL B received \($sum.ride.updates) pose rides with no PeakXR peer in the room" end)
     end),
    (if $modded or $sum.peakxrLoaded != true then empty
     else "FAIL B has PeakXR loaded: switch it back to vanilla (docs/testing.md, Modded B) or pass --modded-b" end),
    # A silent network, for whoever reads a red step beside it: Photon logs the loss up to 10 s after the last packet (b66:
    # the pickup of two-hand answered 5.4 s late; a whole round void from feed on).
    ($b[] | select(.type == "log" and ((.text // "") | test("^(Connection lost|Disconnected from)"))) | .t as $t
     | ([$bcps[] | select(.t > $t - 12 and .t < $t)] + [[$bcps[] | select(.t >= $t)] | first | values] | map(.name)) as $near
     | "INFO B lost a connection, its network silent some seconds before: \(.text[0:90]); around \($near | join(", "))"),
    "INFO B ended: \($sum.endReason); \($sum.checkpoints) checkpoints, \($sum.samples) samples, \($sum.errors) logged errors",
    peers
  ]
| .[]
' || echo "FAIL checker: jq could not read the logs"
island "$B" B

if [[ -s "$DONE" ]]; then
    # A run without VR skips every VR step, and one that stopped early never reached the rest: neither proves the mod.
    # A modded B is a handshake peer, so net.pose on A streams to it (rides, plus a few events in the grace window);
    # a vanilla B never is one, so A sends no pose at all.
    jq -r --argjson modded "$MODDED" \
        '(.sent151 // 0) as $e | (.sentRide // 0) as $r
        | (if $modded then
             (if $e + $r > 0 then "PASS A sent \($e + $r) pose packets (event 151: \($e), ride: \($r))"
              else "FAIL A sent no pose packets to the modded B (event 151: 0, ride: 0)" end)
           elif $e == 0 and $r == 0 then "PASS A sent no pose (event 151: 0, ride: 0)"
           else "FAIL A sent pose packets with no PeakXR peer in the room (event 151: \($e), ride: \($r))" end),
        (if .reason == "script done" then "PASS A finished its script" else "FAIL A stopped early: \(.reason)" end),
        (if .vr then "PASS A ran in VR" else "FAIL A ran without VR: every VR step skipped" end),
        (if .fail == 0 then empty else "FAIL A logged \(.fail) failed step(s) (see a-mptest.log)" end),
        "INFO A ended: \(.reason); \(.pass) pass, \(.fail) fail, \(.skip) skip, vr=\(.vr)"' "$DONE" \
        || echo "FAIL a-done.json: jq could not read it (cut short?)"
else
    echo "FAIL a-done.json missing: the VR side did not finish"
fi

# The vanilla third observer C (-mprole c), only when its summary belongs to this run: both observers copy the same
# lobby.json time into lobbyTime (B as host or joiner, C as joiner), or C never joined and ended during this run.
local csum="$DIR/c-summary.json" own
if [[ -s "$csum" ]]; then
    # Under set -e a failing jq in a bare assignment would end the script: a cut-short file is a FAIL, not a stop.
    own="$(jq -rn --slurpfile b "$SUM" --slurpfile c "$csum" '
        $b[0].lobbyTime as $bl | $c[0].lobbyTime as $cl | $c[0].t as $ct
        | if ($bl != null and $cl != null and (($cl - $bl) | fabs) < 1)
             or ($cl == null and ($bl == null or ($ct != null and $ct >= $bl)))
          then "current"
          else "INFO c-summary.json is from an earlier run (C lobby \($cl), this run \($bl)): ignored" end' 2>/dev/null)" \
        || own=unreadable
    if [[ "$own" == unreadable ]]; then
        echo "FAIL c-summary.json: jq could not read it (cut short?)"
    elif [[ "$own" != current ]]; then
        echo "$own"
    elif [[ "$MODDED" != true ]]; then
        echo "FAIL c-summary.json present: the three-client run needs --modded-b (B modded)"
    else
        jq -r '
          (if .lobbyTime == null then "FAIL C never joined the host'"'"'s lobby: \(.endReason)"
           else
             (if .ride == null then "FAIL c-summary.json has no ride count (old observer? mise run build-observer)" else empty end),
             (if .peakxrLoaded == true then "FAIL C has PeakXR loaded: C must run vanilla" else empty end),
             (if (.remotePlayersSeen // 0) >= 2 then empty
              else "FAIL C saw \(.remotePlayersSeen // 0) remote player(s); the three-client run needs A and B" end),
             (if .exceptions == 0 then "PASS C logged no exceptions"
              else "FAIL C logged \(.exceptions) exception(s): \(.firstExceptions // [] | map(.e) | join(" | "))" end),
             (if .unknownEventErrors == 0 then "PASS C logged no unknown-event errors"
              else "FAIL C logged \(.unknownEventErrors) unknown-event error(s)" end),
             (if .event151 == 0 then "PASS C received no event 151" else "FAIL C received event 151 \(.event151) time(s)" end),
             (if .saveSame == null then "FAIL C logged no quicksave fingerprints (observer without the progress guard?)"
              elif .saveSame then "PASS C quicksave unchanged: \(.saveEnd)"
              else "FAIL C quicksave changed: \(.saveStart) -> \(.saveEnd)" end),
             (if .ride == null then empty
              elif (.ride.updates // 0) > 0 then "PASS C ignored \(.ride.updates) pose rides (\(.ride.bytes) bytes) from actor \(.ride.actor)"
              else "FAIL C saw no pose ride: A never rode (B not modded, or the ride off on A: see its [compat] line)" end)
           end),
          "INFO C ended: \(.endReason); \(.checkpoints) checkpoints seen"' "$csum" 2>/dev/null \
            || echo "FAIL c-summary.json: jq could not read it (cut short?)"
        [[ -s "$DIR/c-observer.jsonl" ]] && island "$DIR/c-observer.jsonl" C
    fi
fi
return 0
}

out="$(checks)"
echo "$out"
not_asserting="$(grep -oP '^RECORD \K\S+' <<<"$out" | sort -u | grep -vxF -f <(tr ' ' '\n' <<<"$RECORD_ONLY" | grep .) | paste -sd ' ' - || true)"
echo "words not asserting: ${not_asserting:-none}"
verdict_exit "$out"
