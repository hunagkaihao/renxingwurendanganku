/** 等待扩展处理同一次真实按钮点击，并返回窗口退出结果。 */
export function waitForEdgeFullscreenExit(): Promise<string> {
  const origin = window.location.origin;
  if (window.location.hostname !== 'localhost' && window.location.hostname !== '127.0.0.1') {
    return Promise.resolve('unsupported-page');
  }
  return new Promise(resolve => {
    const timeout = window.setTimeout(() => finish('timeout'), 3500);
    function finish(status: string) {
      window.clearTimeout(timeout);
      window.removeEventListener('message', onResult);
      resolve(status);
    }
    function onResult(event: MessageEvent) {
      const result = event.data;
      if (event.source === window && event.origin === origin && result &&
          result.type === 'terminal:edge-fullscreen-result' && typeof result.status === 'string') {
        finish(result.status);
      }
    }
    window.addEventListener('message', onResult);
  });
}
