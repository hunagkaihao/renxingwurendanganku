<script setup lang="ts">
import { computed, ref } from 'vue'; import { ElMessage } from 'element-plus'; import { getLogs } from '../api/wcs'; import type { LogRecord } from '../types/wcs';
import { formatPlcLogFeedback } from '../lib/plc-log-display';
const grade=ref('INFO'); const msgSnip=ref('%'); const max=ref(200); const rows=ref<LogRecord[]>([]); const sortKey=ref<keyof LogRecord>('id'); const sortOrder=ref<'ascending'|'descending'>('descending'); const options=['INFO','ERROR','WARN','FATAL','DEBUG','ALL'];
const displayRows = computed(() => rows.value.map(row => ({ ...row, feedback: formatPlcLogFeedback(row.message ?? '') })));
const sortedRows=computed(()=>[...displayRows.value].sort((a,b)=>String(a[sortKey.value]??'').localeCompare(String(b[sortKey.value]??''),'zh-CN',{numeric:true})*(sortOrder.value==='ascending'?1:-1))); function sortChange({prop,order}:{prop:keyof LogRecord;order:'ascending'|'descending'|null}){if(order){sortKey.value=prop;sortOrder.value=order;}}
async function query(){try{rows.value=await getLogs({grade:grade.value==='ALL'?'%':grade.value,msgSnip:msgSnip.value||'%',logCntMax:max.value});}catch{ElMessage.error('日志查询失败');}}
</script>
<template>
  <section class="page-view">
    <div class="page-heading"><h1>日志查询</h1></div>
    <div class="content-card filter-card">
      <el-form class="filter-form" label-position="top" @submit.prevent="query">
        <el-form-item label="日志级别">
          <el-select v-model="grade" class="filter-control">
            <el-option v-for="item in options" :key="item" :label="item" :value="item" />
          </el-select>
        </el-form-item>
        <el-form-item label="消息片段">
          <el-input v-model="msgSnip" class="filter-control message-input" placeholder="默认查询全部消息" clearable />
        </el-form-item>
        <el-form-item label="返回数量">
          <el-input-number v-model="max" class="filter-control" :min="1" :max="10000" controls-position="right" />
        </el-form-item>
        <el-form-item class="filter-submit">
          <el-button type="primary" @click="query">查询日志</el-button>
        </el-form-item>
      </el-form>
    </div>
    <div class="content-card log-table">
      <el-table
        :data="sortedRows"
        row-key="id"
        border
        max-height="max(240px, 64vh)"
        scrollbar-always-on
        :scrollbar-tabindex="0"
        @sort-change="sortChange"
      >
        <el-table-column prop="id" label="ID" width="80" sortable="custom" />
        <el-table-column prop="date" label="时间" width="164" sortable="custom" />
        <el-table-column prop="grade" label="级别" width="80" sortable="custom" />
        <el-table-column prop="source" label="来源" width="162" class-name="log-text" sortable="custom" />
        <el-table-column prop="message" label="消息" min-width="260" class-name="log-text" sortable="custom">
          <template #default="{ row }">
            <template v-if="row.feedback">
              <div>{{ row.feedback.message }}</div>
              <div class="plc-feedback">
                <strong>{{ row.feedback.label }}</strong>
                <dl class="plc-feedback-fields">
                  <div v-for="field in row.feedback.fields" :key="field.label">
                    <dt>{{ field.label }}</dt>
                    <dd>{{ field.value }}</dd>
                  </div>
                </dl>
                <details>
                  <summary>原始报文</summary>
                  <code>{{ row.feedback.raw }}</code>
                </details>
              </div>
            </template>
            <template v-else>{{ row.message }}</template>
          </template>
        </el-table-column>
      </el-table>
    </div>
  </section>
</template>

<style scoped>
.filter-card { margin-bottom: 20px; padding: 20px 22px; }
.filter-form { display: flex; flex-wrap: wrap; align-items: flex-end; gap: 12px 16px; }
.filter-form :deep(.el-form-item) { margin: 0; max-width: 100%; }
.filter-control { width: 170px; max-width: 100%; }
.message-input { width: 300px; }
.log-table { min-width: 0; overflow: hidden; }
.log-table :deep(td.log-text .cell) {
  text-align: left;
  white-space: pre-wrap;
  overflow-wrap: anywhere;
  word-break: normal;
}
.plc-feedback { margin: 6px 0; padding: 6px 10px; background: #f4f7fb; border-radius: 8px; }
.plc-feedback-fields { display: flex; flex-wrap: wrap; gap: 2px 14px; margin: 2px 0; }
.plc-feedback-fields div { display: flex; flex-wrap: wrap; column-gap: 5px; }
.plc-feedback-fields dt { color: #526078; }
.plc-feedback-fields dd { margin: 0; font-weight: 600; }
.plc-feedback summary { cursor: pointer; color: var(--wcs-primary); }

@media (max-width: 560px) {
  .filter-card { padding: 16px; }
  .filter-form { align-items: stretch; flex-direction: column; }
  .filter-control, .filter-submit .el-button { width: 100%; }
}
</style>
