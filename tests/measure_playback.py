"""Measure the live MediaMTX player without recording screen contents.

Uses the installed Edge engine through Python Playwright; closes its own browser.
Receive-to-display is a browser-side delay, not full phone-to-PC latency.
"""
import argparse
import json
import re
import statistics
import time
from datetime import datetime, timezone
import urllib.request
from pathlib import Path

parser = argparse.ArgumentParser()
parser.add_argument("output")
parser.add_argument("--init-script")
parser.add_argument("--native", action="store_true", help="Read the actual LanMirror WebView2 statistics")
parser.add_argument("--max-buffer-ms", type=float, default=60)
parser.add_argument("--min-fps", type=float, default=25)
parser.add_argument("--seconds", type=int, default=4)
args = parser.parse_args()
with urllib.request.urlopen("http://127.0.0.1:8787/api/info", timeout=3) as response:
    info = json.load(response)
if info["status"] != "正在投屏":
    raise SystemExit("Phone must be streaming before measurement")

if args.native:
    samples = []
    for _ in range(max(args.seconds, 10)):
        with urllib.request.urlopen("http://127.0.0.1:8787/api/info", timeout=3) as response:
            playback = json.load(response).get("playback")
        if not playback:
            raise SystemExit("Waiting for native player statistics")
        updated = datetime.fromisoformat(re.sub(r"\.(\d+)", lambda m: "." + m[1][:6].ljust(6, "0"), playback["updatedAt"]))
        if (datetime.now(timezone.utc)-updated).total_seconds() > 3:
            raise SystemExit("Native player statistics are stale")
        if not samples or playback["updatedAt"] != samples[-1]["updatedAt"]:
            samples.append(playback)
        time.sleep(1.1)
    result = {"engine": "actual LanMirror WebView2", "samples": samples}
    for source, name in [("framesPerSecond", "decodedFps"), ("jitterBufferMs", "jitterBufferMs"),
                         ("decodeMs", "decodeMs"), ("receiveToDisplayMs", "receiveToDisplayMedianMs")]:
        values = [s["stats"][source] for s in samples if s["stats"][source] is not None]
        result[name] = statistics.median(values) if values else None
    result["droppedFrames"] = sum(s["stats"]["droppedFrames"] for s in samples)
    result["freezes"] = sum(s["stats"]["freezes"] for s in samples)
    result["passed"] = (result["decodedFps"] >= args.min_fps and result["jitterBufferMs"] <= args.max_buffer_ms
                        and result["droppedFrames"] == 0 and result["freezes"] == 0)
    Path(args.output).write_text(json.dumps(result, ensure_ascii=False, indent=2), encoding="utf-8")
    print(json.dumps({k:v for k,v in result.items() if k != "samples"}, ensure_ascii=False, indent=2))
    raise SystemExit(0 if result["passed"] else 1)

from playwright.sync_api import sync_playwright

with sync_playwright() as p:
    browser = p.chromium.launch(
        executable_path="C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe",
        headless=True, args=["--autoplay-policy=no-user-gesture-required"])
    try:
        page = browser.new_page(viewport={"width": 780, "height": 720})
        page.add_init_script("""(() => {
          window.probePeers = []; window.probeFrames = [];
          const Original = window.RTCPeerConnection;
          window.RTCPeerConnection = class extends Original {
            constructor(...args) { super(...args); window.probePeers.push(this); }
          };
          window.addEventListener('DOMContentLoaded', () => {
            const v = document.querySelector('video');
            const frame = (now, m) => {
              window.probeFrames.push({time:now, delay:m.receiveTime === undefined ? null : m.expectedDisplayTime-m.receiveTime});
              v.requestVideoFrameCallback(frame);
            };
            v.requestVideoFrameCallback(frame);
          });
        })();""")
        if args.init_script:
            page.add_init_script(Path(args.init_script).read_text(encoding="utf-8-sig"))
        errors = []
        page.on("pageerror", lambda error: errors.append(str(error)))
        page.goto(info["playerUri"], wait_until="load")
        page.wait_for_function("document.querySelector('video').videoWidth > 0", timeout=20000)
        page.wait_for_timeout(2000)
        samples = []
        for _ in range(args.seconds*2+1):
            samples.append(page.evaluate("""async () => {
              const pc = window.probePeers.find(p => p.connectionState === 'connected');
              if (!pc) throw new Error('No connected peer');
              const reports = [...(await pc.getStats()).values()];
              const s = reports.find(s => s.type === 'inbound-rtp' && s.kind === 'video');
              const codec = reports.find(c => c.id === s.codecId);
              const v = document.querySelector('video');
              return {time:performance.now(), framesDecoded:s.framesDecoded, framesDropped:s.framesDropped,
                packetsLost:s.packetsLost, jitter:s.jitter, jitterBufferDelay:s.jitterBufferDelay,
                jitterBufferTargetDelay:s.jitterBufferTargetDelay, jitterBufferEmittedCount:s.jitterBufferEmittedCount,
                jitterBufferMinimumDelay:s.jitterBufferMinimumDelay,
                totalDecodeTime:s.totalDecodeTime, freezeCount:s.freezeCount || 0,
                width:v.videoWidth, height:v.videoHeight, codec:codec.mimeType,
                decoder:s.decoderImplementation, rendered:window.probeFrames.length,
                bufferTargets:pc.getReceivers().filter(r=>r.track.kind==='video').map(r=>({jitter:r.jitterBufferTarget,playout:r.playoutDelayHint}))};
            }"""))
            page.wait_for_timeout(500)
        frames = page.evaluate("window.probeFrames")
        first, last = samples[0], samples[-1]
        elapsed = (last["time"] - first["time"]) / 1000
        decoded = last["framesDecoded"] - first["framesDecoded"]
        emitted = last["jitterBufferEmittedCount"] - first["jitterBufferEmittedCount"]
        delays = sorted(f["delay"] for f in frames if f["time"] >= first["time"] and f["delay"] is not None)
        gaps = [b["time"]-a["time"] for a,b in zip(frames,frames[1:]) if a["time"] >= first["time"]]
        result = {
            "engine": browser.version, "headless": True, "durationSeconds": elapsed,
            "decodedFps": decoded / elapsed, "renderedFps": (last["rendered"]-first["rendered"])/elapsed,
            "jitterBufferMs": (last["jitterBufferDelay"]-first["jitterBufferDelay"])*1000/max(emitted,1),
            "minimumJitterBufferMs": (last["jitterBufferMinimumDelay"]-first["jitterBufferMinimumDelay"])*1000/max(emitted,1),
            "decodeMs": (last["totalDecodeTime"]-first["totalDecodeTime"])*1000/max(decoded,1),
            "droppedFrames": last["framesDropped"]-first["framesDropped"],
            "lostPackets": last["packetsLost"]-first["packetsLost"],
            "freezes": last["freezeCount"]-first["freezeCount"],
            "receiveToDisplayMedianMs": statistics.median(delays) if delays else None,
            "receiveToDisplayP95Ms": delays[int((len(delays)-1)*.95)] if delays else None,
            "renderGapP95Ms": sorted(gaps)[int((len(gaps)-1)*.95)] if gaps else None,
            "errors": errors, "samples": samples,
        }
        result["passed"] = (not errors and result["decodedFps"] >= args.min_fps and
                            result["jitterBufferMs"] <= args.max_buffer_ms)
        Path(args.output).write_text(json.dumps(result, ensure_ascii=False, indent=2), encoding="utf-8")
        print(json.dumps({k:v for k,v in result.items() if k != "samples"}, ensure_ascii=False, indent=2))
        if not result["passed"]:
            raise SystemExit(1)
    finally:
        browser.close()
