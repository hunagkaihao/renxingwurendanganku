<script setup lang="ts">
import { computed, onMounted, onUnmounted, ref } from 'vue';
import { ElMessage } from 'element-plus';
import { getPlcTags } from '../api/wcs';
import { formatPlcTag } from '../lib/plc-tag-display';
import { hubConnection, startHub } from '../services/signalr';
import type { PlcTag } from '../types/wcs';

type SortField = 'monitorTagName' | 'monitorTagAddr' | 'monitorTagValue';
type SortOrder = 'ascending' | 'descending';

const plcTags = ref<PlcTag[]>([]);
const sortField = ref<SortField>('monitorTagName');
const sortOrder = ref<SortOrder>('ascending');

const sortedPlcTags = computed(() => {
  const direction = sortOrder.value === 'ascending' ? 1 : -1;
  return plcTags.value.map(tag => ({ ...tag, display: formatPlcTag(tag) })).sort((left, right) =>
    String(left[sortField.value]).localeCompare(
      String(right[sortField.value]), 'zh-CN', { numeric: true }
    ) * direction
  );
});

function updatePlc(data: PlcTag[]) {
  plcTags.value = data;
}

function sortChange({ prop, order }: { prop: SortField; order: SortOrder | null }) {
  if (order) {
    sortField.value = prop;
    sortOrder.value = order;
  }
}

onMounted(async () => {
  hubConnection.on('UpdatePlcTags', updatePlc);
  try {
    plcTags.value = await getPlcTags();
    await startHub();
  } catch {
    ElMessage.error('点位数据加载失败');
  }
});

onUnmounted(() => {
  hubConnection.off('UpdatePlcTags', updatePlc);
});
</script>

<template>
  <section class="page-view">
    <div class="page-heading"><div><h1>点位监控</h1></div></div>
    <div class="content-card monitor-card">
      <h2>PLC 点位</h2>
      <el-table :data="sortedPlcTags" row-key="monitorTagName" border scrollbar-always-on @sort-change="sortChange">
        <el-table-column prop="monitorTagName" label="变量名称" sortable="custom" width="205">
          <template #default="{ row }">
            <strong v-if="row.display">{{ row.display.label }}</strong>
            <div :class="{ 'tag-identifier': row.display }">{{ row.monitorTagName }}</div>
          </template>
        </el-table-column>
        <el-table-column prop="monitorTagAddr" label="变量地址" sortable="custom" width="145" />
        <el-table-column prop="monitorTagValue" label="变量值" sortable="custom" min-width="260">
          <template #default="{ row }">
            <div class="tag-value">
              <strong v-if="row.monitorTagQuality === 'Bad'" class="bad-quality">读取异常（Bad）</strong>
              <div v-if="row.display?.fields.length" class="tag-fields">
                <span v-for="field in row.display.fields" :key="field.label">
                  <span v-if="field.label" class="field-label">{{ field.label }}</span>
                  <strong>{{ field.value }}</strong>
                </span>
              </div>
              <details v-if="row.display?.fields.length">
                <summary>原始值</summary>
                <code>{{ row.monitorTagValue }}</code>
              </details>
              <code v-else>{{ row.monitorTagValue || '—' }}</code>
            </div>
          </template>
        </el-table-column>
      </el-table>
    </div>
  </section>
</template>

<style scoped>
.monitor-card { padding: 18px; }
.monitor-card h2 { margin: 0 0 16px; font-size: 17px; }
.tag-identifier { color: var(--wcs-muted); font-size: 12px; overflow-wrap: anywhere; }
.tag-value { text-align: left; overflow-wrap: anywhere; }
.tag-fields { display: flex; flex-wrap: wrap; gap: 4px 16px; }
.field-label { margin-right: 6px; color: #526078; }
.tag-value summary { cursor: pointer; color: var(--wcs-primary); font-size: 12px; }
.bad-quality { display: block; color: #b42318; }
</style>
