// Playback diagnostics, low-latency WebRTC hints, muted-audio sync decoupling, and stall watchdog.
(() => {
  const Peer = window.RTCPeerConnection;
  let peer, previous, previousAudio, displayDelay = null;
  let fullStream = null;
  let desiredMuted = null;
  let desiredVolume = 1.0;
  let screenW = 0, screenH = 0;
  let highLatencyStreak = 0;
  const startedAt = performance.now();

  const applyReceiverTargets = pc => {
    if (!pc || typeof pc.getReceivers !== 'function') return;
    for (const r of pc.getReceivers()) {
      if (!r || !r.track) continue;
      const targetMs = r.track.kind === 'video' ? 30 : 40;
      try { if ('jitterBufferTarget' in r) r.jitterBufferTarget = targetMs; } catch (_) {}
      try { if ('playoutDelayHint' in r) r.playoutDelayHint = targetMs / 1000; } catch (_) {}
    }
  };

  const applyAudioMode = () => {
    const video = document.querySelector('video');
    if (!video) return;
    const muted = desiredMuted !== null ? desiredMuted : video.muted;
    video.muted = muted;
    try { video.volume = Math.max(0, Math.min(1, desiredVolume)); } catch (_) {}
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
      this.addEventListener('track', evt => {
        if (evt.streams && evt.streams[0]) fullStream = evt.streams[0];
        applyReceiverTargets(this);
        queueMicrotask(applyAudioMode);
      });
      this.addEventListener('connectionstatechange', () => {
        if (this.connectionState === 'connected') {
          applyReceiverTargets(this);
          applyAudioMode();
        }
      });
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

      // Self-healing watchdog: flush wedged jitter buffer or post-minimize backlog after 4s sustained lag.
      const degraded = jitterBufferMs > 350 || (displayDelay !== null && displayDelay > 450);
      if (degraded && performance.now() - startedAt > 15000) {
        highLatencyStreak++;
        if (highLatencyStreak >= 4) {
          highLatencyStreak = 0;
          location.reload();
        }
      } else {
        highLatencyStreak = 0;
      }
    }, 1000);
  });
})();
