// Show the phone screen cleanly in normal window, or edge-to-edge fill in fullscreen / mini-window.
(() => {
  let width = 0, height = 0;
  let fillViewport = false;
  let lastTopHover = null;

  const layout = () => {
    const video = document.querySelector('video');
    if (!video || !video.videoWidth || !video.videoHeight) return;
    document.documentElement.style.background = '#000';
    document.body.style.background = '#000';
    video.style.background = '#000';
    const w = width || video.videoWidth, h = height || video.videoHeight;
    const area = document.documentElement;
    // Only apply edge-to-edge fill zoom in landscape mode; portrait always stays complete (fit/contain) like before.
    const shouldFill = fillViewport && w > h;
    const scale = shouldFill
      ? Math.max(area.clientWidth / w, area.clientHeight / h)
      : Math.min(area.clientWidth / w, area.clientHeight / h);
    video.style.position = 'absolute';
    video.style.objectFit = 'cover';
    video.style.width = w * scale + 'px';
    video.style.height = h * scale + 'px';
    video.style.left = (area.clientWidth - w * scale) / 2 + 'px';
    video.style.top = (area.clientHeight - h * scale) / 2 + 'px';
  };

  window.chrome.webview.addEventListener('message', event => {
    const msg = event.data;
    if (!msg) return;
    if (msg.action === 'fillMode' && typeof msg.fill === 'boolean') {
      if (fillViewport !== msg.fill) {
        fillViewport = msg.fill;
        layout();
      }
      return;
    }
    if (msg.action !== 'screen' || !Number.isInteger(msg.width) || !Number.isInteger(msg.height) ||
        msg.width <= 0 || msg.height <= 0 || msg.width > 16384 || msg.height > 16384) return;
    if (msg.width === width && msg.height === height) return;
    width = msg.width; height = msg.height;
    layout();
  });

  window.addEventListener('mousemove', e => {
    const topZone = e.clientY <= 28;
    const farAway = e.clientY > 68;
    if (topZone && lastTopHover !== true) {
      lastTopHover = true;
      window.chrome.webview.postMessage({ action: 'fsHover', top: true });
    } else if (farAway && lastTopHover !== false) {
      lastTopHover = false;
      window.chrome.webview.postMessage({ action: 'fsHover', top: false });
    }
  });

  window.addEventListener('DOMContentLoaded', () => {
    document.documentElement.style.background = '#000';
    document.body.style.background = '#000';
    document.body.style.overflow = 'hidden';
    const video = document.querySelector('video');
    if (!video) return;
    video.style.background = '#000';
    video.addEventListener('loadedmetadata', layout);
    video.addEventListener('resize', layout);
    layout();
  });
  window.addEventListener('resize', layout);
})();
