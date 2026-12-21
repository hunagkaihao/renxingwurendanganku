<template>
  <div v-if="authorized" class="manual-inventory">
    <header>
      <h1>物料补录</h1>
      <button type="button" :disabled="saving" @click="back">返回</button>
    </header>
    <main>
      <form @submit.prevent="submit">
        <label>补录类型
          <select v-model="direction" :disabled="saving" @change="resetLocation">
            <option value="in">人工放入（补录入库）</option>
            <option value="out">人工取走（补录出库）</option>
          </select>
        </label>
        <label>完整物料条码
          <input v-model.trim="barcode" required autocomplete="off" :disabled="saving" @input="confirmed = false" />
        </label>
        <fieldset class="manual-inventory-location" :disabled="saving || locationsLoading || !!locationError">
          <legend>密集架库位（必选）</legend>
          <div class="manual-inventory-location-options">
            <label v-for="(label, index) in locationLabels" :key="label">
              {{ label }}
              <select :value="locationParts[index]" :disabled="index > 0 && !locationParts[index - 1]"
                @change="selectLocationPart(index, $event)">
                <option value="">请选择{{ label }}</option>
                <option v-for="part in locationOptions[index]" :key="part" :value="part">
                  {{ index === 1 ? (faceLabels[part] || part) : part }}
                </option>
              </select>
            </label>
          </div>
        </fieldset>
        <p v-if="locationsLoading" role="status">正在加载密集架库位…</p>
        <div v-else-if="locationError">
          <p class="manual-inventory-error" role="alert">{{ locationError }}</p>
          <button type="button" @click="loadLocations">重新加载库位</button>
        </div>
        <p v-else-if="!availableLocations.length" role="status">当前没有可补录{{ direction === 'in' ? '入库的空库位' : '出库的在库库位' }}。</p>
        <label class="manual-inventory-confirm">
          <input v-model="confirmed" type="checkbox" :disabled="saving" />
          我已核对实物，并确认样品已{{ direction === 'in' ? '放入该库位' : '从该库位取走' }}。
        </label>
        <p>请使用已在 WMS 登记的物料条码。补录会直接更新库存。</p>
        <button type="submit" :disabled="saving || locationsLoading || !confirmed || !barcode || !cellCode">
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
import { SampleCell, adjustManualInventory, rackLocations, rackOptions, readSampleCells,
  sampleBarcode, sampleWorkflowError, selectedRackCode } from '../../lib/sample-workflow';
import { sampleDestinations } from '../../lib/terminal-auth';
import { isTerminalAdmin } from '../../lib/terminal-registration';

/** 管理员在确认实际位置后，登记已发生的人工库存变动。 */
@Component
export default class ManualInventory extends AbpBase {
  /** 补录方向，默认与打开此页的业务方向一致。 */
  direction: 'in' | 'out' = 'in';
  /** 已在 WMS 登记的完整实物条码。 */
  barcode = '';
  /** 库位各段显示名称和货架面的现场叫法。 */
  locationLabels = ['列', '面', '层', '节', '位'];
  faceLabels: Record<string, string> = { '1': '1：左', '2': '2：右' };
  /** 按列、面、层、节、位保存选择，空字符串表示该段未选定。 */
  locationParts = ['', '', '', '', ''];
  /** WMS 返回的柜门和库位清单。 */
  locations: SampleCell[] = [];
  /** 库位加载状态及失败原因。 */
  locationsLoading = false;
  locationError = '';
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

  /** 入库可选空库位，出库可选已有实物的库位。 */
  get availableLocations() {
    const inbound = this.direction === 'in';
    return rackLocations(this.locations.filter(cell => cell.cellType === 'Cell' && cell.warehouseId === 1 &&
      cell.runStatus === 'Enable' && cell.cellStatus === (inbound ? 'Nohave' : 'Have') &&
      Boolean(sampleBarcode(cell.materialCode)) !== inbound));
  }

  /** 只显示与当前选择前缀对应的下一段选项。 */
  get locationOptions() { return rackOptions(this.availableLocations, this.locationParts); }

  /** 提交时使用 WMS 完整库位码，未选齐时为空。 */
  get cellCode() { return selectedRackCode(this.availableLocations, this.locationParts); }

  /** 进入页面后从来源路由读取默认方向，再加载库位。 */
  mounted() {
    this.direction = this.$route.query.direction === 'out' ? 'out' : 'in';
    return this.loadLocations();
  }

  /** 加载最新库位，失败时清空旧数据并允许重新加载。 */
  async loadLocations() {
    if (!this.authorized || this.locationsLoading) return;
    this.locationsLoading = true;
    this.locationError = '';
    try {
      this.locations = await readSampleCells();
    } catch (error) {
      this.locations = [];
      this.locationError = '加载密集架库位失败，请重新加载。';
    } finally {
      this.locationsLoading = false;
    }
  }

  /** 切换补录方向或完成补录后重置库位和实物确认。 */
  resetLocation() {
    this.locationParts = ['', '', '', '', ''];
    this.confirmed = false;
  }

  /** 修改上一级时清空后续各段，并要求重新确认实物。 */
  selectLocationPart(index: number, event: Event) {
    const value = (event.currentTarget as HTMLSelectElement).value;
    this.locationParts = this.locationParts.map((part, offset) => offset < index ? part : offset === index ? value : '');
    this.confirmed = false;
  }

  /** 返回打开本页的留样或取样流程，直接打开时返回首页。 */
  back() {
    if (this.saving) return;
    const from = this.$route.query.from;
    this.$router.replace({ name: typeof from === 'string' && sampleDestinations.indexOf(from) >= 0 ? from : 'client' });
  }

  /** 仅在条码、库位和实物确认齐备时提交库位补录。 */
  async submit() {
    if (!this.authorized || this.saving || this.locationsLoading || !this.confirmed || !this.barcode || !this.cellCode) return;
    this.saving = true;
    this.message = '';
    this.error = '';
    try {
      await adjustManualInventory(this.barcode, this.cellCode, this.direction === 'in');
      this.message = `${this.barcode} 已${this.direction === 'in' ? '补录入库至' : '补录出库，原库位为'} ${this.cellCode}。`;
      this.barcode = '';
      this.resetLocation();
      await this.loadLocations();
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
.manual-inventory-location { min-width: 0; margin: 0; padding: 0; border: 0; }
.manual-inventory-location legend { margin-bottom: 6px; font-weight: 600; }
.manual-inventory-location-options { display: grid; grid-template-columns: repeat(auto-fit, minmax(100px, 1fr)); gap: 10px; }
input:not([type='checkbox']), select { width: 100%; min-height: 44px; padding: 8px 12px; border: 1px solid #8fa7bc; border-radius: 8px; background: white; }
.manual-inventory-confirm { display: flex; align-items: center; gap: 8px; }
.manual-inventory-confirm input { width: 20px; height: 20px; flex-shrink: 0; }
button { min-height: 44px; padding: 8px 18px; border: 1px solid #8fa7bc; border-radius: 8px; background: #e5edf4; color: #1b3753; cursor: pointer; }
button[type='submit'] { justify-self: start; background: #205fa9; color: white; }
button:disabled { opacity: .55; cursor: default; }
.manual-inventory-error { color: #a12424; }
</style>
