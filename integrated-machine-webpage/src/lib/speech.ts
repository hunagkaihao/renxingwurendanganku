/** 使用浏览器语音合成播报中文。设备使用系统当前的声音输出。 */
export function handleSpeak(text: string, rate = 1): void {
  if (typeof window === 'undefined' || !window.speechSynthesis || !window.SpeechSynthesisUtterance) return;

  try {
    const utterance = new window.SpeechSynthesisUtterance(text);
    utterance.lang = 'zh-CN';
    utterance.rate = rate;
    const localVoice = window.speechSynthesis.getVoices()
      .find(voice => voice.localService && voice.lang.toLowerCase().replace('_', '-') === 'zh-cn');
    if (localVoice) utterance.voice = localVoice;

    window.speechSynthesis.speak(utterance);
  } catch (error) {
    // 语音服务暂不可用时，页面仍可正常办理留样和取样。
    console.warn('终端语音播报不可用', error);
  }
}

/** 停止浏览器当前的语音播报。 */
export function handleStop(): void {
  if (typeof window !== 'undefined' && window.speechSynthesis) window.speechSynthesis.cancel();
}
