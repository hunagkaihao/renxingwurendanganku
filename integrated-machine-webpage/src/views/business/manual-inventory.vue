<template>
  <div v-if="authorized" class="manual-inventory">
    <header>
      <h1>物料补录</h1>
      <button type="button" :disabled="saving" @click="back">返回</button>
    </header>
    <main>
      <form @submit.prevent="submit">
        <label>补录类型
          <select v-model="direction" :disabled="saving || locationsLoading || inventoryLoading" @change="changeDirection">
            <option value="in">人工放入（补录入库）</option>
            <option value="out">人工取走（补录出库）</option>
          </select>
        </label>
        <label v-if="direction === 'in'">完整物料条码
          <input v-model.trim="barcode" required autocomplete="off" :disabled="saving" @input="confirmed = false" />
        </label>
        <fieldset v-if="direction === 'in'" class="manual-inventory-location" :disabled="saving || locationsLoading || !!locationError">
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
        <template v-if="direction === 'in'">
          <p v-if="locationsLoading" role="status">正在加载密集架库位…</p>
          <div v-else-if="locationError">
            <p class="manual-inventory-error" role="alert">{{ locationError }}</p>
            <button type="button" @click="loadLocations">重新加载库位</button>
          </div>
          <p v-else-if="!availableLocations.length" role="status">当前没有可补录入库的空库位。</p>
        </template>
        <section v-else class="manual-inventory-stock" aria-label="在库样品">
          <h2>在库样品</h2>
          <div class="manual-inventory-search">
            <label>按库位或实物条码查询
              <input v-model="inventoryFilter" autocomplete="off" :disabled="saving || inventoryLoading"
                @keydown.enter.prevent="searchInventory" />
            </label>
            <button type="button" :disabled="saving || inventoryLoading" @click="searchInventory">查询库存</button>
          </div>
          <p v-if="inventoryLoading" role="status">正在查询库存…</p>
          <p v-else-if="inventoryError" class="manual-inventory-error" role="alert">{{ inventoryError }}</p>
          <p v-else-if="!inventory.length" role="status">暂无符合条件的在库样品。</p>
          <div v-else class="manual-inventory-table" tabindex="0" role="region" aria-label="在库样品列表，可滚动">
            <table>
              <thead><tr><th scope="col">库位</th><th scope="col">样品名称</th><th scope="col">实物条码</th><th scope="col">操作</th></tr></thead>
              <tbody>
                <tr v-for="cell in inventory" :key="cell.id" :class="{ 'is-selected': isStockSelected(cell) }">
                  <td>{{ cell.cellCode }}</td><td>{{ cell.sampleName || '—' }}</td><td>{{ cell.materialBarcode }}</td>
                  <td><button type="button" :disabled="saving || !canSelectStock(cell)" @click="selectStock(cell)"
                    :aria-pressed="isStockSelected(cell)">
                    {{ isStockSelected(cell) ? '已选择' : (canSelectStock(cell) ? '选择库位' : '不可补录') }}
                  </button></td>
                </tr>
              </tbody>
            </table>
          </div>
          <nav v-if="inventoryTotal > 0" class="manual-inventory-pagination" aria-label="在库样品分页">
            <button type="button" :disabled="saving || inventoryLoading || inventoryPage <= 1"
              @click="loadInventory(inventoryPage - 1)">上一页</button>
            <span>第 {{ inventoryPage }} / {{ inventoryPageCount }} 页 · 共 {{ inventoryTotal }} 条</span>
            <button type="button" :disabled="saving || inventoryLoading || inventoryPage >= inventoryPageCount"
              @click="loadInventory(inventoryPage + 1)">下一页</button>
          </nav>
          <template v-if="selectedStocks.length">
            <p role="status">已选 {{ selectedStocks.length }} 条</p>
            <ul class="manual-inventory-selection" aria-label="已选出库样品">
              <li v-for="cell in selectedStocks" :key="cell.id">
                <span>{{ cell.cellCode }} · {{ cell.materialBarcode }}</span>
                <button type="button" :disabled="saving || inventoryLoading"
                  :aria-label="'取消选择库位 ' + cell.cellCode" @click="selectStock(cell)">取消选择</button>
              </li>
            </ul>
          </template>
        </section>
        <div class="manual-inventory-actions">
          <label class="manual-inventory-confirm">
            <input v-model="confirmed" type="checkbox" :disabled="saving || !hasSelection" />
            <span>{{ direction === 'in' ? '我已核对实物，并确认样品已放入该库位。' : '我已核对实物，并确认所选样品均已从对应库位取走。' }}</span>
          </label>
          <button type="submit" :disabled="!canSubmit">
            {{ saving ? '正在提交…' : '确认补录' }}
          </button>
        </div>
        <p>请使用已在 WMS 登记的物料条码。补录会直接更新库存。</p>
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
import { SampleCell, adjustManualInventory, rackLocations, rackOptions, readSampleCells, readSampleInventory,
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
  /** 补录出库使用 WMS 分页库存，查询条件和最近一次分页条件分别保存。 */
  inventory: SampleCell[] = [];
  inventoryFilter = '';
  inventoryQuery = '';
  inventoryPage = 1;
  inventoryTotal = 0;
  inventoryLoading = false;
  inventoryError = '';
  /** 跨页和查询保留已选库存行及其实际库位码、实物条码。 */
  selectedStocks: SampleCell[] = [];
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

  /** 补录入库可选本仓库中可用且无货的密集架库位。 */
  get availableLocations() {
    return rackLocations(this.locations.filter(cell => cell.cellType === 'Cell' && cell.warehouseId === 1 &&
      cell.runStatus === 'Enable' && cell.cellStatus === 'Nohave' && !sampleBarcode(cell.materialCode)));
  }

  /** 只显示与当前选择前缀对应的下一段选项。 */
  get locationOptions() { return rackOptions(this.availableLocations, this.locationParts); }

  /** 页数使用库存接口的每页 10 条和当前查询总数计算。 */
  get inventoryPageCount() { return Math.ceil(this.inventoryTotal / 10); }

  /** 补录入库使用库位下拉框对应的 WMS 原始编码。 */
  get cellCode() {
    return selectedRackCode(this.availableLocations, this.locationParts);
  }

  /** 入库需要完整库位，出库需要至少选中一条在库记录。 */
  get hasSelection() {
    return this.direction === 'out' ? this.selectedStocks.length > 0 : !!this.cellCode;
  }

  /** 仅允许提交已确认的有效条码及库位。 */
  get canSubmit() {
    return this.authorized && !this.saving && !this.locationsLoading && !this.inventoryLoading &&
      this.confirmed && this.hasSelection && (this.direction === 'out' || !!this.barcode);
  }

  /** 进入页面后从来源路由读取默认方向，再加载库位。 */
  mounted() {
    this.direction = this.$route.query.direction === 'out' ? 'out' : 'in';
    return this.direction === 'out' ? this.loadInventory(1) : this.loadLocations();
  }

  /** 切换操作类型后加载对应数据，并清除上一次操作的表单和结果。 */
  changeDirection() {
    this.resetLocation();
    this.barcode = '';
    this.message = '';
    this.error = '';
    return this.direction === 'out' ? this.searchInventory() : this.loadLocations();
  }

  /** 用新查询条件从第一页重新查询库存。 */
  searchInventory() {
    if (this.saving || this.inventoryLoading) return;
    this.inventoryQuery = this.inventoryFilter.trim();
    return this.loadInventory(1);
  }

  /** 加载当前页库存，保留操作员已选的样品。 */
  async loadInventory(page: number) {
    if (!this.authorized || this.inventoryLoading) return;
    this.inventoryLoading = true;
    this.inventoryError = '';
    this.inventory = [];
    this.inventoryTotal = 0;
    try {
      const result = await readSampleInventory(this.inventoryQuery, page);
      this.inventory = result.items;
      this.inventoryTotal = result.totalCount;
      this.inventoryPage = page;
    } catch (error) {
      this.inventoryError = '加载在库样品失败，请重新查询。';
    } finally {
      this.inventoryLoading = false;
    }
  }

  /** 只允许选择本仓库可用且有条码的在库货架库位。 */
  canSelectStock(cell: SampleCell) {
    return cell.cellType === 'Cell' && cell.warehouseId === 1 && cell.runStatus === 'Enable' &&
      cell.cellStatus === 'Have' && !!cell.cellCode && !!sampleBarcode(cell.materialBarcode);
  }

  /** 判断该库位是否属于当前出库选择。 */
  isStockSelected(cell: SampleCell) {
    return this.selectedStocks.some(selected => selected.id === cell.id);
  }

  /** 切换库存行的选中状态，选择范围变动后重新核对实物。 */
  selectStock(cell: SampleCell) {
    if (this.direction !== 'out' || this.saving || this.inventoryLoading) return;
    if (this.isStockSelected(cell)) {
      this.selectedStocks = this.selectedStocks.filter(selected => selected.id !== cell.id);
    } else if (this.canSelectStock(cell)) {
      this.selectedStocks.push(cell);
    } else {
      return;
    }
    this.confirmed = false;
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
    this.selectedStocks = [];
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
    if (!this.canSubmit) return;
    this.saving = true;
    this.message = '';
    this.error = '';
    try {
      if (this.direction === 'out') {
        await this.submitStockOut();
        return;
      }
      await adjustManualInventory(this.barcode, this.cellCode, true);
      this.message = `${this.barcode} 已补录入库至 ${this.cellCode}。`;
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

  /** 逐条使用单库位补录接口，保留明确失败和未提交的记录供操作员处理。 */
  async submitStockOut() {
    const processed = new Set<number>();
    const failures: string[] = [];
    let succeeded = 0;
    let attempted = 0;
    for (const cell of this.selectedStocks) {
      attempted++;
      try {
        await adjustManualInventory(cell.materialBarcode, cell.cellCode, false);
        processed.add(cell.id);
        succeeded++;
      } catch (error) {
        const status = error.response ? error.response.status : 0;
        if (status === 401 || status === 403) {
          const body = error.response.data;
          const detail = (body && body.error && body.error.message) || '当前会话无补录权限，请使用管理员账号重新登录。';
          failures.push(`${cell.cellCode} · ${cell.materialBarcode}：${detail}`);
          break;
        }
        if (!status || status >= 500) {
          processed.add(cell.id);
          failures.push(`${cell.cellCode} · ${cell.materialBarcode}：补录结果未确认，请核对库存后再决定是否重试。`);
          break;
        }
        failures.push(`${cell.cellCode} · ${cell.materialBarcode}：${sampleWorkflowError(error)}`);
      }
    }
    const pending = this.selectedStocks.length - attempted;
    if (pending) failures.push(`还有 ${pending} 条未提交，已保留所选记录。`);
    this.selectedStocks = this.selectedStocks.filter(cell => !processed.has(cell.id));
    this.confirmed = false;
    if (succeeded) this.message = `已补录出库 ${succeeded} 条。`;
    if (failures.length) this.error = failures.join('\n');
    if (processed.size) await this.loadInventory(1);
  }
}
</script>

<style scoped>
.manual-inventory { height: 100vh; overflow-y: auto; overscroll-behavior-y: contain; background: #e5edf4; color: #1b3753; font-size: 18px; line-height: 1.5; }
header { display: flex; align-items: center; justify-content: space-between; padding: 14px 28px; background: #205fa9; color: white; }
h1 { font-size: 30px; }
main { padding: 20px; }
form { max-width: 860px; margin: 0 auto; display: grid; gap: 18px; padding: 24px; background: #f9fbfd; border: 1px solid #b7c8d7; border-radius: 16px; }
label { display: grid; gap: 6px; font-weight: 600; }
.manual-inventory-location { min-width: 0; margin: 0; padding: 0; border: 0; }
.manual-inventory-location legend { margin-bottom: 6px; font-weight: 600; }
.manual-inventory-location-options { display: grid; grid-template-columns: repeat(auto-fit, minmax(118px, 1fr)); gap: 10px; }
.manual-inventory-stock { min-width: 0; display: grid; gap: 12px; }
.manual-inventory-stock h2 { margin: 0; font-size: 24px; }
.manual-inventory-search { display: flex; align-items: end; gap: 10px; }
.manual-inventory-search label { flex: 1; min-width: 0; }
.manual-inventory-table { max-height: clamp(140px, 32vh, 360px); overflow: auto; overscroll-behavior-x: contain; }
.manual-inventory-table table { width: 100%; border-collapse: separate; border-spacing: 0; }
.manual-inventory-table th, .manual-inventory-table td { padding: 10px; border-bottom: 1px solid #d7e2ec; text-align: left; font-size: 18px; }
.manual-inventory-table th { position: sticky; top: 0; background: #f9fbfd; }
.manual-inventory-table td { overflow-wrap: anywhere; }
.manual-inventory-table td:first-child, .manual-inventory-table td:last-child { white-space: nowrap; }
.manual-inventory-table .is-selected { background: #e5f0ff; }
.manual-inventory-pagination { display: flex; flex-wrap: wrap; align-items: center; justify-content: space-between; gap: 8px; }
.manual-inventory-selection { max-height: 180px; overflow-y: auto; list-style: none; margin: 0; padding: 0; }
.manual-inventory-selection li { display: flex; align-items: center; justify-content: space-between; gap: 8px; padding: 4px 0; border-bottom: 1px solid #d7e2ec; }
.manual-inventory-selection span { min-width: 0; overflow-wrap: anywhere; }
input:not([type='checkbox']), select { width: 100%; min-height: 52px; padding: 8px 12px; border: 1px solid #8fa7bc; border-radius: 8px; background: white; font-size: 18px; }
.manual-inventory-actions { display: flex; align-items: center; justify-content: space-between; gap: 12px; }
.manual-inventory-confirm { display: flex; align-items: center; gap: 10px; min-height: 48px; }
.manual-inventory-confirm input { width: 24px; height: 24px; flex-shrink: 0; }
button { min-height: 48px; padding: 8px 18px; border: 1px solid #8fa7bc; border-radius: 8px; background: #e5edf4; color: #1b3753; font-size: 18px; white-space: nowrap; cursor: pointer; }
button[type='submit'] { flex-shrink: 0; background: #205fa9; color: white; }
button:disabled { opacity: .55; cursor: default; }
.manual-inventory-error { color: #a12424; white-space: pre-line; overflow-wrap: anywhere; }
@media (max-width: 520px) {
  header { padding-inline: 16px; }
  main { padding: 12px; }
  form { padding: 16px; }
  .manual-inventory-search { display: grid; }
  .manual-inventory-search button { justify-self: start; }
}
</style>
