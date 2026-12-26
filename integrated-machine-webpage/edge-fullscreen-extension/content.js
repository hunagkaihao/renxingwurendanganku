/** 在真实按钮事件中处理浏览器全屏，避免异步转发时丢失点击和页面焦点。 */
document.addEventListener('click', async event => {
  if (!event.isTrusted || document.fullscreenElement ||
      !(event.target instanceof Element) || !event.target.closest('[data-terminal-exit-fullscreen]') ||
      !/^#\/userregister\/?(?:\?.*)?$/.test(location.hash)) return;

  let status = 'extension-error';
  try {
    const result = await chrome.runtime.sendMessage({ type: 'terminal:exit-edge-fullscreen', pageUrl: location.href });
    status = result?.status ?? status;
  } catch {
    // 扩展可能刚被重新加载，由页面提示刷新。
  }
  window.postMessage({ type: 'terminal:edge-fullscreen-result', status }, location.origin);
}, true);
