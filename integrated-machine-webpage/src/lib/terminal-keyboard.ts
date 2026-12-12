/** 在光标处插入字符或替换选区，省略字符时执行退格，并触发原输入框的绑定。 */
export function typeTerminalKey(input: HTMLInputElement, key?: string): void {
    if (input.disabled || input.readOnly) return;
    const end = input.selectionEnd === null ? input.value.length : input.selectionEnd;
    let start = input.selectionStart === null ? end : input.selectionStart;
    if (key === undefined && start === end) {
        start = Array.from(input.value.slice(0, start)).slice(0, -1).join('').length;
    }
    input.setRangeText(key || '', start, end, 'end');
    input.dispatchEvent(new Event('input', { bubbles: true }));
}
