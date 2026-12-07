// Playback diagnostics, low-latency WebRTC hints, A/V sync decoupling, and stall watchdog.
(() => {
  const Peer = window.RTCPeerConnection;
  const queryParams = new URLSearchParams(window.location.search);
  const lowLatencyMode = queryParams.get('lowLatency') !== '0';
  let peer, previous, previousAudio, displayDelay = null;
  let fullStream = null;
  let videoOnlyStream = null;
  let audioOnlyStream = null;
  let decoupledAudioEl = null;
  let desiredMuted = queryParams.get('muted') === 'true';
  let desiredVolume = 1.0;
  let screenW = 0, screenH = 0;
  let highLatencyStreak = 0;
  let audioHighLatencyStreak = 0;
  let audioFlushedOnce = false;
  const startedAt = performance.now();

  const decoupleAudioVideoSync = sdp => {
    if (!sdp || !sdp.includes('m=audio ') || !sdp.includes('m=video ')) return sdp;
    const eol = sdp.includes('\r\n') ? '\r\n' : '\n';
    const lines = sdp.split(eol);
    let section = '';
    const out = lines.map(line => {
      if (line.startsWith('m=')) {
        section = line.startsWith('m=audio ') ? 'audio' : line.startsWith('m=video ') ? 'video' : 'other';
        return line;
      }
      if (line.startsWith('a=msid-semantic:')) {
        return 'a=msid-semantic: WMS *';
      }
      if (section === 'audio' && line.startsWith('a=msid:')) {
        const match = /^a=msid:(\S+)(.*)$/.exec(line);
        if (match && !match[1].endsWith('-audio')) {
          return `a=msid:${match[1]}-audio${match[2]}`;
        }
      }
      return line;
    });
    return out.join(eol);
  };

  const ensureAudioElement = () => {
    if (decoupledAudioEl && decoupledAudioEl.isConnected) return decoupledAudioEl;
    let el = document.getElementById('lanmirror-audio');
    if (!el && document.body) {
      el = document.createElement('audio');
      el.id = 'lanmirror-audio';
      el.autoplay = true;
      el.style.display = 'none';
      document.body.appendChild(el);
    }
    decoupledAudioEl = el;
    return el;
  };

  const applyReceiverTargets = pc => {
    if (!pc || typeof pc.getReceivers !== 'function') return;
    for (const r of pc.getReceivers()) {
      if (!r || !r.track) continue;
      const targetMs = lowLatencyMode
        ? (r.track.kind === 'video' ? 15 : 30)
        : (r.track.kind === 'video' ? 30 : 40);
      try { if ('jitterBufferTarget' in r) r.jitterBufferTarget = targetMs; } catch (_) {}
      try { if ('playoutDelayHint' in r) r.playoutDelayHint = targetMs / 1000; } catch (_) {}
    }
  };

  const guardVideoSrcObject = video => {
    if (!lowLatencyMode || !video || video.__lanMirrorGuarded) return;
    const desc = Object.getOwnPropertyDescriptor(HTMLMediaElement.prototype, 'srcObject');
    if (!desc || !desc.get || !desc.set) return;
    video.__lanMirrorGuarded = true;
    Object.defineProperty(video, 'srcObject', {
      configurable: true,
      get() { return desc.get.call(this); },
      set(val) {
        // Prevent MediaMTX reader.html from overwriting <video> with the decoupled audio-only MediaStream,
        // which otherwise flushes Keyframe #1 and freezes the picture until the next IDR keyframe.
        if (val instanceof MediaStream && val.getVideoTracks().length === 0 && videoOnlyStream) {
          return;
        }
        desc.set.call(this, val);
      }
    });
  };

  const applyAudioMode = () => {
    const video = document.querySelector('video');
    if (!video) return;
    guardVideoSrcObject(video);
    const muted = desiredMuted !== null ? desiredMuted : video.muted;
    const clampedVol = Math.max(0, Math.min(1, desiredVolume));

    if (lowLatencyMode) {
      video.muted = true;
      if (videoOnlyStream && video.srcObject !== videoOnlyStream) {
        video.srcObject = videoOnlyStream;
        video.play().catch(() => {});
      }
      if (audioOnlyStream) {
        const audioEl = ensureAudioElement();
        if (audioEl) {
          audioEl.muted = muted;
          try { audioEl.volume = clampedVol; } catch (_) {}
          if (muted) {
            if (audioEl.srcObject !== null) audioEl.srcObject = null;
          } else {
            if (audioEl.srcObject !== audioOnlyStream) audioEl.srcObject = audioOnlyStream;
            if (audioEl.paused) audioEl.play().catch(() => {});
          }
        }
      }
      return;
    }

    if (decoupledAudioEl) {
      decoupledAudioEl.muted = true;
      decoupledAudioEl.srcObject = null;
    }
    video.muted = muted;
    try { video.volume = clampedVol; } catch (_) {}
    if (!fullStream) return;
    const videoTracks = fullStream.getVideoTracks();
    if (muted && videoTracks.length > 0) {
      // Detach muted audio track so Chromium does not delay video to lip-sync with muted audio.
      const current = video.srcObject;
      if (!current || current === fullStream || current.getAudioTracks().length > 0) {
        video.srcObject = new MediaStream(videoTracks);
        video.play().catch(() => {});
      }
    } else if (!muted && video.srcObject !== fullStream) {
      video.srcObject = fullStream;
      video.play().catch(() => {});
    }
  };

  const captureScreenshot = () => {
    const video = document.querySelector('video');
    if (!video || !video.videoWidth || !video.videoHeight) return;
    const vw = video.videoWidth, vh = video.videoHeight;
    const sw = screenW || vw, sh = screenH || vh;
    const scale = Math.min(vw / sw, vh / sh);
    const cw = Math.max(1, Math.round(sw * scale));
    const ch = Math.max(1, Math.round(sh * scale));
    const cx = Math.max(0, Math.round((vw - cw) / 2));
    const cy = Math.max(0, Math.round((vh - ch) / 2));
    const canvas = document.createElement('canvas');
    canvas.width = cw;
    canvas.height = ch;
    const ctx = canvas.getContext('2d');
    if (!ctx) return;
    ctx.drawImage(video, cx, cy, cw, ch, 0, 0, cw, ch);
    window.chrome.webview.postMessage({ action: 'screenshot-data', dataUrl: canvas.toDataURL('image/png') });
  };

  window.RTCPeerConnection = class extends Peer {
    constructor(...args) {
      super(...args);
      peer = this;
      previous = null;
      previousAudio = null;
      videoOnlyStream = null;
      audioOnlyStream = null;
      this.addEventListener('track', evt => {
        if (evt.streams && evt.streams[0]) fullStream = evt.streams[0];
        if (evt.track) {
          if (evt.track.kind === 'video') {
            videoOnlyStream = new MediaStream([evt.track]);
          } else if (evt.track.kind === 'audio') {
            audioOnlyStream = new MediaStream([evt.track]);
          }
        }
        applyReceiverTargets(this);
        queueMicrotask(applyAudioMode);
        setTimeout(applyAudioMode, 0);
      });
      this.addEventListener('connectionstatechange', () => {
        if (this.connectionState === 'connected') {
          applyReceiverTargets(this);
          applyAudioMode();
        }
      });
    }

    setRemoteDescription(desc) {
      if (lowLatencyMode && desc && typeof desc.sdp === 'string') {
        try {
          const nextSdp = decoupleAudioVideoSync(desc.sdp);
          if (nextSdp !== desc.sdp) {
            desc = { type: desc.type, sdp: nextSdp };
          }
        } catch (_) {}
      }
      return super.setRemoteDescription(desc);
    }
  };

  if (window.chrome && window.chrome.webview) {
    window.chrome.webview.addEventListener('message', event => {
      const msg = event.data;
      if (!msg) return;
      if (msg.action === 'audioRoute' && typeof msg.muted === 'boolean') {
        desiredMuted = msg.muted;
        applyAudioMode();
      } else if (msg.action === 'volume' && typeof msg.value === 'number' && Number.isFinite(msg.value)) {
        desiredVolume = Math.max(0, Math.min(1, msg.value));
        applyAudioMode();
      } else if (msg.action === 'screen' && Number.isInteger(msg.width) && Number.isInteger(msg.height) && msg.width > 0 && msg.height > 0) {
        screenW = msg.width;
        screenH = msg.height;
      } else if (msg.action === 'screenshot') {
        captureScreenshot();
      } else if (msg.action === 'reconnect') {
        location.reload();
      }
    });
  }

  window.addEventListener('DOMContentLoaded', () => {
    const video = document.querySelector('video');
    if (!video) return;
    guardVideoSrcObject(video);
    video.addEventListener('loadedmetadata', applyAudioMode);
    if (video.requestVideoFrameCallback) {
      const frame = (_, metadata) => {
        displayDelay = metadata.receiveTime === undefined ? null : metadata.expectedDisplayTime - metadata.receiveTime;
        video.requestVideoFrameCallback(frame);
      };
      video.requestVideoFrameCallback(frame);
    }
    setInterval(async () => {
      if (!peer || peer.connectionState !== 'connected') {
        previous = null;
        previousAudio = null;
        highLatencyStreak = 0;
        audioHighLatencyStreak = 0;
        audioFlushedOnce = false;
        return;
      }
      applyReceiverTargets(peer);
      applyAudioMode();
      const stats = [...(await peer.getStats()).values()];
      const current = stats.find(s => s.type === 'inbound-rtp' && s.kind === 'video');
      const currentAudio = stats.find(s => s.type === 'inbound-rtp' && s.kind === 'audio');
      let audioJitterBufferMs = 0;
      if (currentAudio) {
        const oldAudio = previousAudio;
        previousAudio = currentAudio;
        if (oldAudio && currentAudio.timestamp > oldAudio.timestamp) {
          const ae = currentAudio.jitterBufferEmittedCount - oldAudio.jitterBufferEmittedCount;
          if (ae > 0) audioJitterBufferMs = (currentAudio.jitterBufferDelay - oldAudio.jitterBufferDelay) * 1000 / ae;
        }
      }
      if (!current) return;
      const old = previous; previous = current;
      if (!old || current.timestamp <= old.timestamp) return;
      const frames = current.framesDecoded - old.framesDecoded;
      const emitted = current.jitterBufferEmittedCount - old.jitterBufferEmittedCount;
      const fps = frames * 1000 / (current.timestamp - old.timestamp);
      const jitterBufferMs = emitted > 0 ? (current.jitterBufferDelay - old.jitterBufferDelay) * 1000 / emitted : 0;
      const rect = video.getBoundingClientRect();
      window.chrome.webview.postMessage({action:'playback',
        viewportWidth:document.documentElement.clientWidth, viewportHeight:document.documentElement.clientHeight,
        displayWidth:rect.width, displayHeight:rect.height, videoWidth:video.videoWidth, videoHeight:video.videoHeight,
        fit:video.style.objectFit,
        framesPerSecond:fps,
        jitterBufferMs,
        audioJitterBufferMs,
        decodeMs:frames > 0 ? (current.totalDecodeTime-old.totalDecodeTime)*1000/frames : 0,
        receiveToDisplayMs:displayDelay,
        droppedFrames:current.framesDropped-old.framesDropped,
        freezes:(current.freezeCount || 0)-(old.freezeCount || 0)});

      // Fast self-healing watchdog: recover wedged video jitter buffer within 2s instead of enduring multi-second lag.
      const degraded = jitterBufferMs > 350 || (displayDelay !== null && displayDelay > 450);
      if (degraded && performance.now() - startedAt > 10000) {
        highLatencyStreak++;
        if (highLatencyStreak >= 2) {
          highLatencyStreak = 0;
          location.reload();
          return;
        }
      } else {
        highLatencyStreak = 0;
      }

      // Audio NetEQ self-healing when playing sound on PC: first flush <audio> sink with zero video flicker, then reload if still wedged.
      if (!desiredMuted && audioJitterBufferMs > 250 && performance.now() - startedAt > 12000) {
        audioHighLatencyStreak++;
        if (audioHighLatencyStreak >= 4) {
          audioHighLatencyStreak = 0;
          if (lowLatencyMode && decoupledAudioEl && audioOnlyStream && !audioFlushedOnce) {
            audioFlushedOnce = true;
            decoupledAudioEl.srcObject = null;
            setTimeout(() => {
              if (!desiredMuted && decoupledAudioEl && audioOnlyStream) {
                decoupledAudioEl.srcObject = audioOnlyStream;
                decoupledAudioEl.play().catch(() => {});
              }
            }, 50);
          } else if (audioJitterBufferMs > 350 && performance.now() - startedAt > 20000) {
            location.reload();
          }
        }
      } else {
        audioHighLatencyStreak = 0;
        if (audioJitterBufferMs < 120) audioFlushedOnce = false;
      }
    }, 1000);
  });
})();
