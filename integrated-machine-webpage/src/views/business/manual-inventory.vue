<template>
  <div v-if="authorized" class="manual-inventory">
    <header>
      <h1>物料补录</h1>
      <button type="button" :disabled="saving" @click="back">返回</button>
    </header>
    <main>
      <form @submit.prevent="submit">
        <label>补录类型
          <select v-model="direction" :disabled="saving" @change="confirmed = false">
            <option value="in">人工放入（补录入库）</option>
            <option value="out">人工取走（补录出库）</option>
          </select>
        </label>
        <label>完整物料条码
          <input v-model.trim="barcode" required autocomplete="off" :disabled="saving" @input="confirmed = false" />
        </label>
        <label>密集架库位
          <input v-model.trim="cellCode" required autocomplete="off" placeholder="列-面-层-节-位，例如 1-2-3-1-2"
            :disabled="saving" @input="confirmed = false" />
        </label>
        <label class="manual-inventory-confirm">
          <input v-model="confirmed" type="checkbox" :disabled="saving" />
          我已核对实物，并确认样品已{{ direction === 'in' ? '放入该库位' : '从该库位取走' }}。
        </label>
        <p>请使用已在 WMS 登记的物料条码。补录会直接更新库存。</p>
        <button type="submit" :disabled="saving || !confirmed || !barcode || !cellCode">
          {{ saving ? '正在提交…' : '确认补录' }}
        </button>
        <p v-if="message" role="status">{{ message }}</p>
        <p v-if="error" class="manual-inventory-error" role="alert">{{ error }}</p>
      </form>
    </main>
  </div>
</template>

<script lang="ts">
import { Component } from 'vue-property-decorator';
import AbpBase from '../../lib/abpbase';
import Util from '../../lib/util';
import { adjustManualInventory, sampleWorkflowError } from '../../lib/sample-workflow';
import { sampleDestinations } from '../../lib/terminal-auth';
import { isTerminalAdmin } from '../../lib/terminal-registration';

/** 管理员在确认实际位置后，登记已发生的人工库存变动。 */
@Component
export default class ManualInventory extends AbpBase {
  /** 补录方向，默认与打开此页的业务方向一致。 */
  direction = this.$route.query.direction === 'out' ? 'out' : 'in';
  /** 实物的完整条码和本次人工操作的密集架库位。 */
  barcode = '';
  cellCode = '';
  /** 确认当前填写的信息对应已经完成的人工实物操作。 */
  confirmed = false;
  /** 保存期间锁定表单，避免重复提交。 */
  saving = false;
  /** 最近一次提交的结果提示。 */
  message = '';
  error = '';

  /** 会话失效或管理员权限变更时隐藏表单。 */
  get authorized() {
    return !!Util.abp.auth.getToken() && isTerminalAdmin(this.$store.state.session.user);
  }

  /** 返回打开本页的留样或取样流程，直接打开时返回首页。 */
  back() {
    if (this.saving) return;
    const from = this.$route.query.from;
    this.$router.replace({ name: typeof from === 'string' && sampleDestinations.indexOf(from) >= 0 ? from : 'client' });
  }

  /** 仅在条码、库位和实物确认齐备时提交库位补录。 */
  async submit() {
    if (!this.authorized || this.saving || !this.confirmed || !this.barcode || !this.cellCode) return;
    this.saving = true;
    this.message = '';
    this.error = '';
    try {
      await adjustManualInventory(this.barcode, this.cellCode, this.direction === 'in');
      this.message = `${this.barcode} 已${this.direction === 'in' ? '补录入库至' : '补录出库，原库位为'} ${this.cellCode}。`;
      this.barcode = '';
      this.cellCode = '';
      this.confirmed = false;
    } catch (error) {
      const status = error.response ? error.response.status : 0;
      this.error = status === 401 || status === 403 ? '当前会话无补录权限，请使用管理员账号重新登录。'
        : status === 0 ? '未收到 WMS 响应，请先到库存列表核对结果。' : sampleWorkflowError(error);
    } finally {
      this.saving = false;
    }
  }
}
</script>

<style scoped>
.manual-inventory { min-height: 100vh; background: #e5edf4; color: #1b3753; }
header { display: flex; align-items: center; justify-content: space-between; padding: 14px 28px; background: #205fa9; color: white; }
h1 { font-size: 26px; }
main { padding: 20px; }
form { max-width: 640px; margin: 0 auto; display: grid; gap: 16px; padding: 24px; background: #f9fbfd; border: 1px solid #b7c8d7; border-radius: 16px; }
label { display: grid; gap: 6px; font-weight: 600; }
input:not([type='checkbox']), select { width: 100%; min-height: 44px; padding: 8px 12px; border: 1px solid #8fa7bc; border-radius: 8px; background: white; }
.manual-inventory-confirm { display: flex; align-items: center; gap: 8px; }
.manual-inventory-confirm input { width: 20px; height: 20px; flex-shrink: 0; }
button { min-height: 44px; padding: 8px 18px; border: 1px solid #8fa7bc; border-radius: 8px; background: #e5edf4; color: #1b3753; cursor: pointer; }
button[type='submit'] { justify-self: start; background: #205fa9; color: white; }
button:disabled { opacity: .55; cursor: default; }
.manual-inventory-error { color: #a12424; }
</style>
