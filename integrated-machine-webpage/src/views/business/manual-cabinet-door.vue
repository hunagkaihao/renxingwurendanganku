<template>
  <div v-if="authorized" class="manual-cabinet-door">
    <header>
      <h1>手动开柜门</h1>
      <button type="button" :disabled="opening" @click="back">返回</button>
    </header>
    <main>
      <form @submit.prevent="openDoor">
        <p v-if="wmsOnly" role="status">当前模式已停用设备操作。</p>
        <template v-else>
          <label for="manual-door-code">柜门</label>
          <select id="manual-door-code" v-model="doorCode" :disabled="loading || opening || !doors.length"
            @change="clearResult">
            <option value="">请选择柜门</option>
            <option v-for="door in doors" :key="door.code" :value="door.code">
              {{ door.number }} 号窗口（{{ door.code }}）
            </option>
          </select>
          <p v-if="loading" role="status">正在读取柜门…</p>
          <div v-else-if="loadError">
            <p class="door-error" role="alert">{{ loadError }}</p>
            <button type="button" @click="loadDoors">重新读取</button>
          </div>
          <p v-else-if="!doors.length" role="status">当前没有可选柜门。</p>
          <button type="submit" :disabled="!canOpen">{{ opening ? '正在下发…' : '开柜门' }}</button>
          <p v-if="notice" role="status">{{ notice }}</p>
          <p v-if="error" class="door-error" role="alert">{{ error }}</p>
        </template>
      </form>
    </main>
  </div>
</template>

<script lang="ts">
import { Component } from 'vue-property-decorator';
import AbpBase from '../../lib/abpbase';
import AppConsts from '../../lib/appconst';
import Util from '../../lib/util';
import { openCabinetDoorManually, readSampleCells, SampleWindow, sampleWindowRows, sampleWorkflowError } from '../../lib/sample-workflow';
import { sampleDestinations } from '../../lib/terminal-auth';
import { isTerminalAdmin } from '../../lib/terminal-registration';

/** 一体机管理员选定一个实体门号并发出独立开锁请求。 */
@Component
export default class ManualCabinetDoor extends AbpBase {
  /** 仅 WMS 模式下停用设备控制。 */
  wmsOnly = AppConsts.wmsOnly;
  /** 当前仓库支持手动选择的柜门，以及管理员选定的门号。 */
  doors: SampleWindow[] = [];
  doorCode = '';
  /** 分别记录柜门配置读取和开锁指令下发的状态。 */
  loading = false;
  opening = false;
  loadError = '';
  /** 最近一次开锁请求的回执或错误。 */
  notice = '';
  error = '';

  /** 管理页面只对持有有效终端会话的管理员显示。 */
  get authorized() {
    return !!Util.abp.auth.getToken() && isTerminalAdmin(this.$store.state.session.user);
  }

  /** 单次下发必须使用当前可选的门号。 */
  get canOpen() {
    return this.authorized && !this.wmsOnly && !this.loading && !this.opening &&
      this.doors.some(door => door.code === this.doorCode);
  }

  /** 进入页面后加载柜门清单。 */
  mounted() { return this.loadDoors(); }

  /** 读取当前仓库已启用的实体窗口，保持现场编号顺序。 */
  async loadDoors() {
    if (!this.authorized || this.wmsOnly || this.loading || this.opening) return;
    this.loading = true;
    this.loadError = '';
    this.doorCode = '';
    try {
      const cells = await readSampleCells();
      const rows = sampleWindowRows(cells.filter(cell =>
        cell.cellType === 'Station' && cell.warehouseId === 1 && cell.runStatus === 'Enable'));
      this.doors = rows.reduce((windows, row) => windows.concat(row.left, row.right), [] as SampleWindow[])
        .filter(window => window.station !== null);
    } catch (error) {
      this.doors = [];
      this.loadError = sampleWorkflowError(error);
    } finally {
      this.loading = false;
    }
  }

  /** 换门后清除上一扇门的操作提示。 */
  clearResult() {
    this.notice = '';
    this.error = '';
  }

  /** 发出单门开锁请求，成功时提示操作者查看实体柜门。 */
  async openDoor() {
    if (!this.canOpen) return;
    const doorCode = this.doorCode;
    this.opening = true;
    this.clearResult();
    try {
      await openCabinetDoorManually(doorCode);
      this.notice = `柜门 ${doorCode} 的开锁指令已下发，请查看现场柜门状态。`;
      this.doorCode = '';
    } catch (error) {
      if (!error.response) {
        this.error = `柜门 ${doorCode} 的开锁结果未确认，请先查看现场柜门状态。`;
        this.doorCode = '';
      } else {
        this.error = sampleWorkflowError(error);
      }
    } finally {
      this.opening = false;
    }
  }

  /** 返回来源业务页，直接进入时返回操作台。 */
  back() {
    if (this.opening) return;
    const from = this.$route.query.from;
    this.$router.replace({ name: typeof from === 'string' && sampleDestinations.indexOf(from) >= 0 ? from : 'client' });
  }
}
</script>

<style scoped>
.manual-cabinet-door { height: 100vh; overflow-y: auto; background: #e5edf4; color: #1b3753; font-size: 18px; }
header { display: flex; align-items: center; justify-content: space-between; gap: 12px; padding: 14px 24px; background: #205fa9; color: white; }
h1 { margin: 0; font-size: 28px; }
main { padding: 20px; }
form { max-width: 640px; margin: 0 auto; display: grid; gap: 14px; padding: 24px; border: 1px solid #b7c8d7; border-radius: 16px; background: #f9fbfd; }
label { font-weight: 600; }
select, button { min-height: 48px; padding: 8px 14px; border: 1px solid #8fa7bc; border-radius: 8px; font: inherit; }
select { width: 100%; background: white; }
button { justify-self: start; background: #e5edf4; color: #1b3753; cursor: pointer; }
button[type='submit'] { background: #205fa9; color: white; }
button:disabled { opacity: .55; cursor: default; }
.door-error { color: #a12424; overflow-wrap: anywhere; }
</style>
