import { handleSpeak } from './speech';

/** 同一条报错短暂消失又被轮询刷回时，八秒内不重复播报。 */
const repeatDelayMs = 8000;

/** 只读取页面错误提示及 iView 错误消息，排除弹窗按钮和成功提示。 */
function readErrorText(element: HTMLElement): string {
  if (!element.matches('.ivu-modal-confirm-head-icon-error')) return element.innerText;

  const dialog = element.closest('.ivu-modal-confirm');
  if (!dialog) return '';
  return Array.from(dialog.querySelectorAll<HTMLElement>('.ivu-modal-confirm-head-title, .ivu-modal-confirm-body'))
    .map(part => part.innerText).join('。');
}

/** 播报新出现的可见错误。观察范围含挂载到 body 的弹窗，返回停止函数。 */
export function observeTerminalErrors(root: HTMLElement): () => void {
  if (typeof MutationObserver === 'undefined') return () => {};

  let visibleErrors = new Set<string>();
  const lastSpoken = new Map<string, number>();
  const scan = () => {
    const now = Date.now();
    lastSpoken.forEach((time, text) => { if (now - time >= repeatDelayMs) lastSpoken.delete(text); });

    const currentErrors = new Set<string>();
    const nodes = root.querySelectorAll<HTMLElement>('[role="alert"], .ivu-message-error span, .ivu-modal-confirm-head-icon-error');
    nodes.forEach(element => {
      if (!element.getClientRects().length || getComputedStyle(element).visibility !== 'visible') return;
      const text = (readErrorText(element) || '').replace(/\s+/g, ' ').trim();
      if (!text || currentErrors.has(text)) return;
      currentErrors.add(text);
      if (visibleErrors.has(text) || lastSpoken.has(text)) return;
      lastSpoken.set(text, now);
      handleSpeak(text.length <= 140 ? text : `${text.slice(0, 140)}。详情请查看屏幕。`);
    });
    visibleErrors = currentErrors;
  };

  const observer = new MutationObserver(scan);
  observer.observe(root, { subtree: true, childList: true, characterData: true, attributes: true,
    attributeFilter: ['class', 'style', 'hidden', 'role'] });
  scan();
  return () => observer.disconnect();
}
