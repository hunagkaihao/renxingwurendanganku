<template>
  <div id="app">
    <router-view></router-view>
  </div>
</template>

<script lang="ts">
import { Component, Vue } from 'vue-property-decorator';
import { observeTerminalErrors } from './lib/terminal-error-speech';

@Component({

})
export default class App extends Vue {
  /** 应用卸载时解除错误播报观察。 */
  private stopErrorSpeech: (() => void) | null = null;

  mounted() {
    document.addEventListener('contextmenu', this.preventContextMenu, true);
    this.stopErrorSpeech = observeTerminalErrors(document.body);
  }

  beforeDestroy() {
    document.removeEventListener('contextmenu', this.preventContextMenu, true);
    if (this.stopErrorSpeech) this.stopErrorSpeech();
  }

  /** 屏蔽触屏长按和鼠标右键产生的浏览器菜单，覆盖挂在页面根节点之外的弹窗。 */
  private preventContextMenu(event: MouseEvent) {
    event.preventDefault();
  }
}
</script>

<style>
html,body{
    width: 100%;
    height: 100%;
    background: #f0f0f0;
    overflow: hidden;
}
html {
  /* 阻止视口横向导航和纵向下拉刷新，页面内部仍可正常滚动。 */
  overscroll-behavior: none;
}
/* 独立滚动区域和挂在 body 下的弹窗也允许拖动滚动，但禁用触屏捏合缩放。 */
* {
  touch-action: pan-x pan-y;
}
body {
  user-select: none;
}
input, textarea, [contenteditable="true"] {
  user-select: text;
}
#app{
  height: 100%;
}
</style>
