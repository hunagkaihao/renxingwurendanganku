<script setup lang="ts">
import { onMounted, ref } from 'vue';
import { ElMessage } from 'element-plus';
import { useRoute, useRouter } from 'vue-router';
import { getOrder } from '../api/wcs';
import { formatPlcConditionInfo } from '../lib/plc-tag-display';
import type { OrderInfo, OrderJob } from '../types/wcs';

const route = useRoute();
const router = useRouter();
const order = ref<OrderInfo | null>(null);
const jobs = ref<OrderJob[]>([]);
const loading = ref(false);

/** 重新读取当前订单及其执行步骤。 */
async function refreshOrder() {
  loading.value = true;
  try {
    const currentOrder = await getOrder(String(route.params.orderCode));
    order.value = currentOrder;
    jobs.value = currentOrder.jobs || [];
  } catch {
    ElMessage.error('订单详情加载失败');
  } finally {
    loading.value = false;
  }
}

onMounted(refreshOrder);
</script>

<template>
  <section class="page-view">
    <div class="page-heading">
      <div>
        <el-button @click="router.back()">返回</el-button>
        <h2>订单详情：{{ order?.orderCode }}</h2>
      </div>
      <div class="heading-actions">
        <el-button type="primary" plain :loading="loading" @click="refreshOrder">刷新订单</el-button>
      </div>
    </div>
    <el-descriptions v-if="order" border>
      <el-descriptions-item label="类型">{{ order.orderType }}</el-descriptions-item>
      <el-descriptions-item label="起点">{{ order.startNodeDisplay || order.startNode }}</el-descriptions-item>
      <el-descriptions-item label="终点">{{ order.endNodeDisplay || order.endNode }}</el-descriptions-item>
    </el-descriptions>
    <el-table :data="jobs" border v-loading="loading">
      <el-table-column prop="id" label="步骤" />
      <el-table-column prop="nodeName" label="执行节点" />
      <el-table-column prop="cmdName" label="命令" />
      <el-table-column prop="state" label="状态" />
      <el-table-column prop="execInfo" label="执行信息" min-width="240">
        <template #default="{ row }">
          <span :title="row.execInfo">{{ formatPlcConditionInfo(row.execInfo ?? '') }}</span>
        </template>
      </el-table-column>
    </el-table>
  </section>
</template>
