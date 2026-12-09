<script setup lang="ts">
import { computed, onMounted, onUnmounted, ref } from 'vue';
import { ElMessage } from 'element-plus';
import { getPlcTags } from '../api/wcs';
import { hubConnection, startHub } from '../services/signalr';
import type { PlcTag } from '../types/wcs';

type SortField = 'monitorTagName' | 'monitorTagAddr' | 'monitorTagValue';
type SortOrder = 'ascending' | 'descending';

const plcTags = ref<PlcTag[]>([]);
const sortField = ref<SortField>('monitorTagName');
const sortOrder = ref<SortOrder>('ascending');

const sortedPlcTags = computed(() => {
  const direction = sortOrder.value === 'ascending' ? 1 : -1;
  return [...plcTags.value].sort((left, right) =>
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
      <el-table :data="sortedPlcTags" border @sort-change="sortChange">
        <el-table-column prop="monitorTagName" label="变量名称" sortable="custom" min-width="150" />
        <el-table-column prop="monitorTagAddr" label="变量地址" sortable="custom" min-width="150" />
        <el-table-column prop="monitorTagValue" label="变量值" sortable="custom" min-width="120" />
      </el-table>
    </div>
  </section>
</template>

<style scoped>
.monitor-card { padding: 18px; }
.monitor-card h2 { margin: 0 0 16px; font-size: 17px; }
</style>
