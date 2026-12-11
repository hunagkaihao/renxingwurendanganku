<template>
  <div id="app">
    <router-view></router-view>
  </div>
</template>

<script lang="ts">
import { Component, Vue } from 'vue-property-decorator';

@Component({

})
export default class App extends Vue {
  mounted() {
    document.addEventListener('contextmenu', this.preventContextMenu, true);
  }

  beforeDestroy() {
    document.removeEventListener('contextmenu', this.preventContextMenu, true);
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
  /* 在视口边界屏蔽横向滑动触发的浏览器前进和后退。 */
  overscroll-behavior-x: none;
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
