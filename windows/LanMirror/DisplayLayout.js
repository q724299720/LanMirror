// Show the complete captured phone area; the fixed encoder canvas can contain letterboxing after rotation.
(() => {
  let width = 0, height = 0;
  const layout = () => {
    const video = document.querySelector('video');
    if (!video || !video.videoWidth || !video.videoHeight) return;
    const w = width || video.videoWidth, h = height || video.videoHeight;
    const area = document.documentElement;
    const scale = Math.min(area.clientWidth / w, area.clientHeight / h);
    video.style.position = 'absolute';
    video.style.objectFit = 'cover';
    video.style.width = w * scale + 'px';
    video.style.height = h * scale + 'px';
    video.style.left = (area.clientWidth - w * scale) / 2 + 'px';
    video.style.top = (area.clientHeight - h * scale) / 2 + 'px';
  };
  window.chrome.webview.addEventListener('message', event => {
    const screen = event.data;
    if (!screen || screen.action !== 'screen' || !Number.isInteger(screen.width) || !Number.isInteger(screen.height) ||
        screen.width <= 0 || screen.height <= 0 || screen.width > 16384 || screen.height > 16384) return;
    if (screen.width === width && screen.height === height) return;
    width = screen.width; height = screen.height;
    layout();
  });
  window.addEventListener('DOMContentLoaded', () => {
    const video = document.querySelector('video');
    if (!video) return;
    video.addEventListener('loadedmetadata', layout);
    video.addEventListener('resize', layout);
    document.body.style.overflow = 'hidden';
    layout();
  });
  window.addEventListener('resize', layout);
})();
