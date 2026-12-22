<template>
  <section class="sample-cabinets" :aria-label="operation + '柜门布局'">
    <header class="sample-cabinet-heading"><h2>{{ operation }}柜门</h2><span>共 22 个窗口</span></header>
    <div class="sample-cabinet-scroll" tabindex="0" aria-label="柜门位置图">
      <div class="sample-cabinet-face">
        <section v-for="row in rows" :key="row.title" class="sample-cabinet-row">
          <h3>{{ row.title }}</h3>
          <div class="sample-cabinet-banks">
            <div v-for="bank in ['left', 'right']" :key="bank" class="sample-door-bank"
              :class="'sample-door-bank-' + row[bank].length" role="group" :aria-label="bank === 'left' ? '左侧' : '右侧'">
              <button v-for="window in row[bank]" :key="window.code" type="button" class="sample-door"
                :data-door-code="window.code" :class="{ 'is-selected': isSelected(window) }"
                :aria-pressed="isSelected(window)" :title="window.station ? window.station.cellName : '未配置'"
                :disabled="!canSelectWindow(window)" @click="selectWindow(window)">
                <strong><span class="sample-door-number">{{ window.number }}</span> {{ window.code }}</strong>
                <small>{{ windowLabel(window) }}</small>
              </button>
            </div>
          </div>
        </section>
      </div>
    </div>
  </section>
</template>

<script lang="ts">
import { Component, Prop } from 'vue-property-decorator';
import AbpBase from '../../../lib/abpbase';
import { SampleCell, SampleTask, SampleWindow, SampleWindowRow, sampleTaskLabel } from '../../../lib/sample-workflow';

/** 留样、取样及仅查询模式共用同一幅实体柜门布局。 */
@Component
export default class SampleCabinets extends AbpBase {
  /** 当前是留样还是取样。 */
  @Prop({ type: String, required: true }) operation!: string;
  /** 固定柜门槽位及相应的 WMS 柜门记录。 */
  @Prop({ type: Array, required: true }) rows!: SampleWindowRow[];
  /** 仅查询模式的点击只标记位置。 */
  @Prop({ type: Boolean, default: false }) readOnly!: boolean;
  /** 主页面当前查看的 WMS 任务主键。 */
  @Prop({ type: Number, default: null }) selectedTaskId!: number | null;
  /** 由主页面按任务方向查找当前柜门的活动任务。 */
  @Prop({ type: Function, required: true }) taskForStation!: (station: SampleCell) => SampleTask | null;
  /** 主页面可按操作和预约状态限制柜门点击。 */
  @Prop({ type: Function, default: null }) canSelectTask!: ((task: SampleTask) => boolean) | null;
  /** 当前页面是否允许通过空闲柜门卡片查询取样重开条件。 */
  @Prop({ type: Boolean, default: false }) canCheckReopen!: boolean;
  /** 仅查询时高亮的实体槽位门号。 */
  previewCode = '';

  /** 优先展示该柜门的活动任务状态，并区分未配置和已停用。 */
  windowLabel(window: SampleWindow): string {
    if (!window.station) return '未配置';
    const task = this.taskForStation(window.station);
    if (task) return sampleTaskLabel(task);
    return window.station.runStatus === 'Enable' ? '当前无任务' : '暂不可用';
  }

  /** 仅查询时按门号高亮，联动模式按 WMS 任务高亮。 */
  isSelected(window: SampleWindow): boolean {
    if (this.readOnly) return this.previewCode === window.code;
    const task = window.station && this.taskForStation(window.station);
    return !!task && task.id === this.selectedTaskId;
  }

  /** 活动柜门选择任务，取样空闲柜门可查询是否能重开。 */
  canSelectWindow(window: SampleWindow): boolean {
    if (this.readOnly) return true;
    const task = window.station && this.taskForStation(window.station);
    return task ? !this.canSelectTask || this.canSelectTask(task)
      : this.canCheckReopen && !!window.station && window.station.runStatus === 'Enable';
  }

  /** 点击只把任务交给主页面，由主页面展示相应操作。 */
  selectWindow(window: SampleWindow) {
    if (!this.canSelectWindow(window)) return;
    if (this.readOnly) {
      this.previewCode = window.code;
      return;
    }
    const task = window.station && this.taskForStation(window.station);
    if (task) this.$emit('select-task', task);
    else if (window.station) this.$emit('check-reopen', window.station.cellCode);
  }
}
</script>

<style scoped lang="less">
.sample-cabinets { min-width: 0; }
.sample-cabinet-heading { display: flex; align-items: baseline; justify-content: space-between; gap: 12px; }
.sample-cabinet-heading h2 { font-size: 20px; }
.sample-cabinet-heading span { color: #52657d; white-space: nowrap; }
.sample-cabinet-scroll { margin-top: 12px; padding: 3px; overflow-x: auto; }
.sample-cabinet-face { min-width: 760px; padding: 14px; border: 1px solid #b1c2d6; border-radius: 12px; background: #eaf0f8; }
.sample-cabinet-row + .sample-cabinet-row { margin-top: 12px; }
.sample-cabinet-row h3 { margin: 0 0 6px; color: #3f5672; font-size: 15px; }
.sample-cabinet-banks { display: grid; grid-template-columns: minmax(0, 1fr) minmax(34px, 8%) minmax(0, 1fr); }
.sample-door-bank { display: grid; gap: 6px; }
.sample-door-bank:nth-child(2) { grid-column: 3; }
.sample-door-bank-5 { grid-template-columns: repeat(5, minmax(0, 1fr)); }
.sample-door-bank-3 { grid-template-columns: repeat(3, minmax(0, 1fr)); }
.sample-door { min-width: 0; min-height: 60px; padding: 7px 4px; display: grid; align-content: center; justify-items: center; gap: 4px; border: 1px solid #91aac8; border-radius: 7px; background: #f6faff; color: #214c83; font: inherit; cursor: pointer; touch-action: manipulation; }
.sample-door strong { white-space: nowrap; font-size: 14px; }
.sample-door-number { display: block; text-align: center; color: #51647b; font-size: 12px; }
.sample-door small { line-height: 1.3; overflow-wrap: anywhere; }
.sample-door:disabled { color: #52657d; background: #e8edf4; border-color: #b0bed1; cursor: default; }
.sample-door.is-selected { border-color: #245896; box-shadow: 0 0 0 2px #245896; background: #dceafd; }
.sample-door:focus, .sample-cabinet-scroll:focus { outline: 2px solid #2865a7; outline-offset: 2px; }
</style>
