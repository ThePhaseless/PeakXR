#!/usr/bin/env python3
"""Did the pulses a VR self-test relied on reach the controller? (#327)

  tools/haptics-check.py RUN HAPTICS     RUN: the run's PeakXR-selftest folder (pulses.jsonl inside, or a-pulses.jsonl
                                         of the two-client test) or the file; HAPTICS: rig-driver.py's haptics.jsonl
  tools/haptics-check.py --self-check

The game logs every pulse it hands to the runtime ("sent"), every one it withholds because Interaction.Haptics is off
("muted") and every cue a step passed on PeakXR's own record ("judged"); its "sound" lines are not read here. HAPTICS
holds what the runtime played. Each runtime event answers for one sent pulse: same hand, at most WINDOW seconds later
(0.25), and where there is a choice the one with the sent strength and length. One driver session records every launch
made in it, so events from before the run's first line or after its last are left out.

Prints FAIL <step> for a cue or refusal pulse with no event, for a judged cue that was never sent, and for an event on
a muted hand. Background feel (Environment, Ambient) is only counted: no step judges it, and a rumble's overlapping
impulses may merge. Exit status, as tools/mp-check.sh: 0 all judged cues felt, 1 any FAIL, 2 something was not tested.
Standard library only.
"""
import bisect, datetime, json, os, statistics, sys

WINDOW = float(os.environ.get("WINDOW", 0.25))
EARLY = 0.02  # two clock reads, each rounded to a millisecond
STRONG = ("Cue", "Alert")  # what a step can judge; the rest is background
FRAME = 0.5  # a judged cue's pulse leaves in its own frame or the next; the slowest frames of a run take this long


def unix(text):
    return datetime.datetime.fromisoformat(text).timestamp()


def rows(path):
    with open(path) as f:
        return [json.loads(line) for line in f if line.strip()]


def spans(runtime):
    """When the recorder was sure to see every event."""
    found, start = [], None
    for row in runtime:
        if row.get("recording"):
            start = unix(row["at"])
        elif "recording" in row and start is not None:
            found.append((start, unix(row["at"])))
            start = None
    if start is not None:  # the recorder was killed: sure only up to its last event
        found.append((start, max([start] + [unix(r["at"]) for r in runtime])))
    return found


def same(pulse, event):
    return abs(pulse["amp"] - event["amplitude"]) <= 0.03 and abs(pulse["sec"] - event["duration_s"]) <= 0.006


def match(sent, events):
    """Gives each event to one pulse: first by strength and length, then whatever is left by time alone."""
    for alike in (True, False):
        for pulse in sent:
            if "event" in pulse:
                continue
            first = bisect.bisect_left(events, pulse["unix"] - EARLY, key=lambda e: e["unix"])
            for event in events[first:]:
                if event["unix"] > pulse["unix"] + WINDOW:
                    break
                if "pulse" not in event and (not alike or same(pulse, event)):
                    pulse["event"], event["pulse"] = event, pulse
                    break


def check(log, runtime):
    """(report lines, exit status)"""
    recorded = spans(runtime)
    events = [{**r, "unix": unix(r["at"])} for r in runtime if "hand" in r]
    first, last = min((r["unix"] for r in log), default=0), max((r["unix"] for r in log), default=0)
    events = sorted(
        (e for e in events if first - EARLY <= e["unix"] <= last + WINDOW), key=lambda e: e["unix"]
    )
    of = lambda kind, hand: [r for r in log if r["kind"] == kind and r["hand"] == hand]
    fails, felt, cues, lost_background, background, altered, lags, unseen, stray = [], 0, 0, 0, 0, 0, [], 0, 0
    for hand in ("left", "right"):
        sent, mine = sorted(of("sent", hand), key=lambda p: p["unix"]), [e for e in events if e["hand"] == hand]
        match(sent, mine)
        judged = {}
        for cue in of("judged", hand):
            due = next((p for p in sent if p["prio"] in STRONG and -0.002 <= p["at"] - cue["at"] <= FRAME), None)
            if due is None:
                fails.append((cue["unix"], f"FAIL {cue['step']} {hand}: {cue['cue']} was judged felt, but no pulse left the game"))
            else:
                judged.setdefault(id(due), []).append(cue)
        for pulse in sent:
            named = judged.get(id(pulse), [])
            # A pulse late in the recording may still be on its way when it stops.
            seen = any(a <= pulse["unix"] and pulse["unix"] + WINDOW <= b for a, b in recorded)
            strong = pulse["prio"] in STRONG
            if event := pulse.get("event"):
                lags.append((event["unix"] - pulse["unix"], pulse["step"]))
                altered += not same(pulse, event)
                felt += len(named)
            elif not seen:
                unseen += len(named)
            elif strong:
                label = " judged as " + ", ".join(c["cue"] for c in named) if named else ""
                what = f"{pulse['prio']} pulse {pulse['amp']:.2f} x {pulse['sec']:.3f} s at {pulse['unix']:.3f}{label}"
                fails.append((pulse["unix"], f"FAIL {pulse['step']} {hand}: {what} never reached the controller"))
            if strong:
                cues += seen
            else:
                background += seen
                lost_background += seen and "event" not in pulse
        loose = [e for e in mine if "pulse" not in e]
        stray += len(loose)
        blamed = set()
        for mute in of("muted", hand):
            for event in loose:
                if id(event) not in blamed and -EARLY <= event["unix"] - mute["unix"] <= WINDOW:
                    blamed.add(id(event))
                    fails.append((event["unix"], f"FAIL {mute['step']} {hand}: a pulse at {event['unix']:.3f} with Interaction.Haptics off"))
    lines = [text for _, text in sorted(fails)]
    lines.append(f"{felt} judged cues felt, {len(fails)} FAIL, {unseen} judged while nothing recorded; {cues} cue pulses recorded")
    lines.append(f"INFO background: {background - lost_background} of {background} pulses reached the controller; "
                 f"{altered} pulses arrived with another strength or length; {stray} runtime pulses no line explains")
    if lags:
        worst = max(lags)
        lines.append(f"INFO lag: median {statistics.median(l for l, _ in lags):.3f} s, max {worst[0]:.3f} s in {worst[1]} (window {WINDOW} s)")
    if not felt and not fails:
        lines.append("UNTESTED: no judged cue was both sent and recorded")
    return lines, 1 if fails else 2 if unseen or not felt else 0


def self_check():
    t0 = datetime.datetime(2026, 1, 1, tzinfo=datetime.timezone.utc).timestamp()
    iso = lambda t: datetime.datetime.fromtimestamp(t0 + t, datetime.timezone.utc).isoformat()
    sent = lambda t, step, amp=0.5, sec=0.03, prio="Alert": {
        "kind": "sent", "step": step, "hand": "left", "unix": t0 + t, "at": t, "amp": amp, "sec": sec, "prio": prio}
    judged = lambda t, step: {"kind": "judged", "step": step, "hand": "left", "unix": t0 + t + 0.4, "at": t, "cue": "TooSteep"}
    muted = lambda t, step: {"kind": "muted", "step": step, "hand": "left", "unix": t0 + t}
    event = lambda t, amp=0.5, sec=0.03, hand="left": {"at": iso(t + 0.01), "hand": hand, "amplitude": amp, "duration_s": sec}
    start, end = {"recording": True, "at": iso(0)}, {"recording": False, "at": iso(100)}

    # A refusal triple over a fire's rumble, a judged tick, and a muted cue.
    triple = [5, 5.07, 5.14]
    log = [sent(t, "vr.1") for t in triple] + [judged(5.07, "vr.1"), sent(5.1, "vr.1", 0.1, 0.2, "Environment")]
    log += [sent(9, "vr.2", 0.2, 0.025, "Cue"), judged(9, "vr.2"), muted(20, "vr.3")]
    log += [{"kind": "sound", "step": "vr.1", "cue": "Refused", "unix": t0 + 5, "at": 5, "miss": None}]
    played = [event(t) for t in triple] + [event(5.1, 0.1, 0.2), event(9, 0.2, 0.025)]

    def verdict(log, played, around=(start, end)):
        lines, status = check([dict(r) for r in log], [around[0], *played, *around[1:]])
        return status, [line for line in lines if line.startswith("FAIL")]

    assert verdict(log, played) == (0, []), verdict(log, played)
    # Seeded defects: each must turn red and name its step.
    for what, bad_log, bad_played, step in (
        ("one knock of a triple dropped", log, played[:1] + played[2:], "vr.1 left"),
        ("a judged tick dropped", log, played[:4], "vr.2 left"),
        ("the pulse on the other hand", log, played[:4] + [event(9, 0.2, 0.025, "right")], "vr.2 left"),
        ("the pulse far too late", log, played[:4] + [event(9.5, 0.2, 0.025)], "vr.2 left"),
        ("a judged cue never sent", [r for r in log if r["kind"] != "sent" or r["step"] != "vr.2"], played[:4], "vr.2 left"),
        ("a judged cue never sent, a rumble after it",
         [r for r in log if r["kind"] != "sent" or r["step"] != "vr.2"] + [sent(9.1, "vr.2", 0.1, 0.2, "Environment")],
         played[:4] + [event(9.1, 0.1, 0.2)], "vr.2 left"),
        ("a pulse while muted", log, played + [event(20.05)], "vr.3 left"),
    ):
        status, fails = verdict(bad_log, bad_played)
        assert status == 1 and len(fails) == 1 and step in fails[0], (what, status, fails)
    # A lost rumble is no step's verdict; a pulse nobody recorded is untested, not dropped.
    assert verdict(log, played[:3] + played[4:]) == (0, [])
    assert verdict(log, played[:4], (start, {"recording": False, "at": iso(8)})) == (2, [])
    assert verdict([], []) == (2, [])
    # Another launch in the same session is not this run's: only an event between this run's lines is unexplained.
    other = [event(-60), event(60), event(12)]
    assert any("1 runtime pulses no line" in line for line in check(log, [start, *played, *other, end])[0])
    print("haptics-check self-check ok: 7 seeded defects found")


def main():
    if sys.argv[1:] == ["--self-check"]:
        return self_check()
    if len(sys.argv) != 3:
        sys.exit(__doc__)
    run = sys.argv[1]
    if os.path.isdir(run):
        run = next((p for n in ("pulses.jsonl", "a-pulses.jsonl") if os.path.exists(p := os.path.join(run, n))), None)
        if run is None:
            sys.exit(f"no pulses.jsonl in {sys.argv[1]}: a flat run, or a build from before #327")
    lines, status = check(rows(run), rows(sys.argv[2]))
    print("\n".join(lines))
    return status


if __name__ == "__main__":
    sys.exit(main())
