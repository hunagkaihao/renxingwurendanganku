/** 仅允许本机注册页的活动标签退出其所在窗口的普通全屏。 */
async function exitTerminalFullscreen(message, sender) {
  if (!sender.tab?.active || sender.frameId !== 0 || !Number.isInteger(sender.tab.windowId) || !sender.url) return 'inactive';
  const frame = new URL(sender.url);
  const page = new URL(message.pageUrl);
  if (page.origin !== frame.origin || !['http:', 'https:'].includes(page.protocol) ||
      !['127.0.0.1', 'localhost'].includes(page.hostname) || !/^#\/userregister\/?(?:\?.*)?$/.test(page.hash)) return 'unsupported-page';

  const current = await chrome.windows.get(sender.tab.windowId);
  if (current.state === 'normal' || current.state === 'maximized') return 'ok';
  if (current.state !== 'fullscreen') return 'unsupported-window';
  await chrome.windows.update(current.id, { state: 'normal' });
  // Edge 的窗口状态可能在全屏退出动画结束后才更新。
  for (let attempt = 0; attempt < 10; attempt++) {
    const { state } = await chrome.windows.get(current.id);
    if (state === 'normal' || state === 'maximized') return 'ok';
    await new Promise(resolve => setTimeout(resolve, 100));
  }
  return 'exit-failed';
}

chrome.runtime.onMessage.addListener((message, sender, respond) => {
  if (message?.type !== 'terminal:exit-edge-fullscreen') return;
  exitTerminalFullscreen(message, sender).then(status => respond({ status }), () => respond({ status: 'exit-failed' }));
  return true;
});
