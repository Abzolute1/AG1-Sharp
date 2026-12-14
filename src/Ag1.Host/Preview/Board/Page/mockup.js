(() => {
  'use strict';
  // sendPrompt(text), the one way a mockup speaks (the mockup tool, 2026-12-10): the board beside it takes this one shape from its own
  // frames alone and the desktop puts the words in the owner's message box, unsent. At most 500 characters; anything else is no message.
  const most = 500;
  const send = (text) => {
    const words = String(text === undefined || text === null ? '' : text).slice(0, most);
    if (words.trim()) window.parent.postMessage({ ag1s: 'prompt', text: words }, '*');
  };
  Object.defineProperty(window, 'sendPrompt', { value: send, writable: false, configurable: false, enumerable: false });

  // How tall its content is, once loaded and whenever that changes: the board draws a fragment that gave no height as tall as this,
  // within its bounds, and takes it only for such a frame.
  let said = 0;
  const measure = () => {
    const root = document.documentElement;
    const height = root ? Math.ceil(root.getBoundingClientRect().height) : 0;
    if (height > 0 && height !== said) {
      said = height;
      window.parent.postMessage({ ag1s: 'height', height }, '*');
    }
  };
  window.addEventListener('load', () => {
    measure();
    if (window.ResizeObserver && document.documentElement) new ResizeObserver(measure).observe(document.documentElement);
  });
})();
