<template>
  <div class="terminal-keys" role="group" aria-label="屏幕键盘" @mousedown.prevent>
    <div v-for="row in rows" :key="row" class="terminal-key-row">
      <button v-for="key in row.split('')" :key="key" type="button" :disabled="disabled" @click="$emit('type-key', key)">{{ key }}</button>
    </div>
    <div class="terminal-key-actions">
      <button type="button" :disabled="disabled || symbols" :aria-pressed="uppercase" @click="uppercase = !uppercase">大写</button>
      <button type="button" :disabled="disabled" :aria-pressed="symbols" @click="symbols = !symbols">符号</button>
      <button type="button" :disabled="disabled" @click="$emit('type-key', ' ')">空格</button>
      <button type="button" :disabled="disabled" @click="$emit('type-key')">退格</button>
    </div>
  </div>
</template>

<script lang="ts">
import { Component, Prop, Vue } from 'vue-property-decorator';

/** 一体机登录和业务表单共用的触屏键盘。 */
@Component
export default class TerminalKeyboard extends Vue {
  /** 表单提交期间禁用全部按键。 */
  @Prop(Boolean) readonly disabled!: boolean;
  /** 当前是否使用大写字母。 */
  uppercase = false;
  /** 当前是否显示符号行。 */
  symbols = false;

  /** 连字符放在数字行，便于直接输入条码和库位。 */
  get rows(): string[] {
    const digits = '1234567890-';
    if (this.symbols) return [digits, '!@#$%^&*()', '_=+[]{}\\|', ';:\'",.<>/?', '\x60~'];
    const letters = ['qwertyuiop', 'asdfghjkl', 'zxcvbnm'];
    return [digits, ...letters.map(row => this.uppercase ? row.toUpperCase() : row)];
  }
}
</script>

<style scoped>
.terminal-keys { max-width: 720px; margin-top: 8px; display: grid; gap: 6px; padding: 8px; border: 1px solid #dce4ef; border-radius: 12px; background: #f2f6fc; }
.terminal-key-row, .terminal-key-actions { display: flex; justify-content: center; gap: 4px; }
.terminal-keys button { flex: 1 1 0; min-width: 0; min-height: 44px; padding: 0; border: 1px solid #dce4ef; border-radius: 6px; background: white; color: #263951; font-size: 17px; cursor: pointer; touch-action: manipulation; }
.terminal-key-row button { max-width: calc((100% - 40px) / 11); }
.terminal-keys button[aria-pressed='true'] { border-color: #7d9fe5; color: #355d9f; background: #eaf1ff; }
.terminal-keys button:disabled { opacity: .55; cursor: default; }
.terminal-keys button:focus-visible { outline: 3px solid #a6bff0; outline-offset: 2px; }
</style>
