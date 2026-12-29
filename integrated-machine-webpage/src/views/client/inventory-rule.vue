<template>
  <main class="inventory-rule">
    <header class="rule-header">
      <router-link v-if="!saving" class="rule-back" :to="{ name: 'client' }">
        <Icon type="ios-arrow-back" /> 返回操作台
      </router-link>
      <span v-else class="rule-back" aria-disabled="true"><Icon type="ios-arrow-back" /> 返回操作台</span>
      <div class="rule-heading">
        <h1>盘库规则设置</h1>
        <button v-if="rule" type="submit" form="inventory-rule-form" class="rule-save" :disabled="saving">
          {{ saving ? '保存中…' : '保存设置' }}
        </button>
      </div>
      <p v-if="loading || notice" class="rule-status" role="status">{{ loading ? '正在读取盘库规则…' : notice }}</p>
      <div v-if="error" class="rule-error">
        <span role="alert">{{ error }}</span>
        <button v-if="!rule" type="button" @click="load">重新读取</button>
      </div>
    </header>

    <form v-if="rule" id="inventory-rule-form" class="rule-card" @submit.prevent="save">
      <fieldset :disabled="saving">
        <legend>盘点任务</legend>
        <label class="rule-toggle">
          <input type="checkbox" v-model="rule.enabled">
          <span>盘点总开关 <strong>{{ rule.enabled ? '开启' : '关闭' }}</strong></span>
        </label>
        <p class="rule-hint">关闭并保存后，设备盘完当前库位并回零，后续库位停止下发。再次开启后按月度规则执行。</p>
      </fieldset>

      <fieldset :disabled="saving">
        <legend>每月盘点时间</legend>
        <div class="rule-time">
          <label>日期
            <select v-model.number="rule.dayOfMonth"><option v-for="day in 31" :key="day" :value="day">{{ day }} 日</option></select>
          </label>
          <label>小时
            <select v-model="hour"><option v-for="value in hours" :key="value" :value="value">{{ value }} 时</option></select>
          </label>
          <label>分钟
            <select v-model="minute"><option v-for="value in minutes" :key="value" :value="value">{{ value }} 分</option></select>
          </label>
        </div>
        <p class="rule-hint">按北京时间执行。所选日期超过当月天数时，于当月最后一天执行。修改日期、时间或盘点列并保存后，本月可按新规则再自动盘点。</p>
      </fieldset>

      <fieldset :disabled="saving">
        <legend>盘点范围</legend>
        <div class="rule-columns">
          <button type="button" :aria-pressed="rule.columns.length === 0" @click="rule.columns = []">全部列</button>
          <button v-for="column in columns" :key="column" type="button"
            :aria-pressed="rule.columns.includes(column)" @click="toggleColumn(column)">
            第 {{ column }} 列{{ rule.availableColumns.includes(column) ? '' : '（已移除）' }}
          </button>
        </div>
        <p class="rule-hint">未选指定列时，盘点整个仓库。</p>
      </fieldset>

    </form>
  </main>
</template>

<script lang="ts">
import { Component, Vue } from 'vue-property-decorator';
import axios, { CancelTokenSource } from 'axios';
import Cookies from 'js-cookie';
import Ajax from '../../lib/ajax';
import AppConsts from '../../lib/appconst';
import Util from '../../lib/util';

/** 盘库规则由 WMS 提供，读取和保存使用同一接口。 */
const inventoryRuleUrl = '/api/Checks/inventory-rule';

/** WMS 返回的盘库规则。空列清单表示全库。 */
interface InventoryRule {
  enabled: boolean;
  dayOfMonth: number;
  timeOfDay: string;
  columns: number[];
  availableColumns: number[];
}

/** 一体机盘库规则页面，读取实际仓库列并保存管理员设置。 */
@Component
export default class InventoryRulePage extends Vue {
  /** 页面编辑中的规则与可选列。 */
  rule: InventoryRule | null = null;
  /** 盘点时刻的小时和分钟，按两位数字提交。 */
  hour = '01';
  minute = '00';
  /** 24 小时制的触屏选项。 */
  hours = Array.from({ length: 24 }, (_, index) => ('0' + index).slice(-2));
  /** 每小时内的分钟选项。 */
  minutes = Array.from({ length: 60 }, (_, index) => ('0' + index).slice(-2));
  /** 加载、保存和操作结果。 */
  loading = false;
  saving = false;
  notice = '';
  error = '';
  /** 离开页面时释放请求，防止迟到响应影响下一次会话。 */
  private request: CancelTokenSource = axios.CancelToken.source();

  /** 已移除的保存列仍可见，管理员可明确从规则中取消。 */
  get columns(): number[] {
    if (!this.rule) return [];
    return Array.from(new Set(this.rule.availableColumns.concat(this.rule.columns))).sort((a, b) => a - b);
  }

  /** 页面初始化时从 WMS 读取规则。 */
  created() { this.load(); }

  /** 保留当前时刻并切换指定的物理列。 */
  toggleColumn(column: number) {
    if (!this.rule) return;
    const current = this.rule.columns;
    this.rule.columns = current.includes(column) ? current.filter(value => value !== column) : current.concat(column);
  }

  /** 加载已保存的规则，失败时可重试。 */
  async load() {
    if (this.loading) return;
    this.loading = true;
    this.error = '';
    try {
      const config = { cancelToken: this.request.token, terminalWorkflow: true };
      const response = await Ajax.get(inventoryRuleUrl, config);
      this.applyResponse(response.data);
    } catch (error) {
      if (!axios.isCancel(error)) this.error = this.errorText(error, '读取失败，请检查 WMS 连接。');
    } finally {
      this.loading = false;
    }
  }

  /** 保存一个完整的规则，等待 WMS 确认后展示成功提示。 */
  async save() {
    if (!this.rule || this.saving) return;
    this.saving = true;
    this.notice = '';
    this.error = '';
    try {
      const config = { cancelToken: this.request.token, terminalWorkflow: true, timeout: 60000 };
      const response = await Ajax.put(inventoryRuleUrl, {
        enabled: this.rule.enabled,
        dayOfMonth: this.rule.dayOfMonth,
        timeOfDay: this.hour + ':' + this.minute,
        columns: this.rule.columns
      }, config);
      const rule = this.applyResponse(response.data);
      this.notice = rule.enabled ? '设置已保存。' : '总开关已关闭，当前库位完成后停止盘点。';
    } catch (error) {
      if (!axios.isCancel(error)) this.error = this.errorText(error, '保存结果未确认，请重新进入页面查看当前规则。');
    } finally {
      this.saving = false;
    }
  }

  /** 校验后再更新表单，避免代理回退到首页时将 HTML 当成规则。 */
  private applyResponse(data: InventoryRule): InventoryRule {
    if (!data || typeof data.enabled !== 'boolean' ||
      !Number.isInteger(data.dayOfMonth) || data.dayOfMonth < 1 || data.dayOfMonth > 31 ||
      typeof data.timeOfDay !== 'string' || !/^([01]\d|2[0-3]):[0-5]\d$/.test(data.timeOfDay) ||
      !Array.isArray(data.columns) || !Array.isArray(data.availableColumns)) {
      throw new Error('盘库接口返回的内容无效，请检查 WMS 版本和 /api 转发配置。');
    }
    this.rule = data;
    [this.hour, this.minute] = data.timeOfDay.split(':');
    return data;
  }

  /** 区分接口缺失、权限、服务异常和网络问题，并保留 WMS 的业务错误。 */
  private errorText(error: any, fallback: string): string {
    const response = error && error.response;
    if (response) {
      const status = response.status;
      if (status === 404 || status === 405) {
        return `盘库规则接口不可用（HTTP ${status}）。请确认 WMS 已部署盘库功能，并检查 /api 转发配置。`;
      }
      if (status === 401) return '管理员会话已失效，请返回操作台重新登录。';
      if (status === 403) return '当前账号无权设置盘库规则，请使用管理员账号登录。';
      const body = response.data;
      if (body && body.error && body.error.message) return body.error.message;
      if (status >= 500) return `盘库规则接口处理失败（HTTP ${status}），请查看 WMS 或网关日志。`;
      return fallback;
    }
    if (error && error.code === 'ECONNABORTED') return '盘库规则接口响应超时。' + fallback;
    return error && !error.config && error.message ? error.message : fallback;
  }

  /** 退出管理页面后结束本次公共终端管理员会话。 */
  beforeDestroy() {
    this.request.cancel();
    Util.abp.auth.clearToken();
    Util.abp.utils.deleteCookie(AppConsts.authorization.encrptedAuthTokenName, Util.abp.appPath);
    this.$store.state.session.user = null;
    Cookies.set('userId', '0');
    Cookies.set('facing', '0');
  }
}
</script>

<style scoped>
.inventory-rule {
  height: 100%; overflow-y: auto; overscroll-behavior: contain; touch-action: pan-y;
  padding: 12px clamp(16px, 5vw, 64px) 48px; color: #17334d; background: #f2f6fb;
}
.rule-header, .rule-card { max-width: 850px; margin: 0 auto; }
.rule-header { position: sticky; top: 0; z-index: 1; padding-bottom: 16px; background: #f2f6fb; }
.rule-back { display: inline-flex; align-items: center; gap: 8px; min-height: 44px; color: #285caa; font-size: 16px; }
.rule-back[aria-disabled="true"] { opacity: .6; }
.rule-heading { display: flex; flex-wrap: wrap; align-items: center; justify-content: space-between; gap: 10px 16px; }
.rule-heading h1 { margin: 0; font-size: clamp(26px, 4vw, 36px); }
.rule-card { padding: clamp(18px, 4vw, 34px); border: 1px solid #d9e5f1; border-radius: 18px; background: white; }
.rule-card fieldset { border: 0; margin: 0 0 24px; padding: 0 0 22px; border-bottom: 1px solid #e1eaf2; }
.rule-card fieldset:last-child { margin: 0; padding: 0; border-bottom: 0; }
.rule-card legend { margin-bottom: 14px; font-size: 19px; font-weight: 700; }
.rule-toggle { min-height: 44px; display: inline-flex; align-items: center; gap: 12px; font-size: 17px; cursor: pointer; }
.rule-toggle input { width: 22px; height: 22px; accent-color: #2d65c7; }
.rule-toggle strong { margin-left: 6px; color: #285caa; }
.rule-hint { margin-top: 10px; color: #51677a; font-size: 15px; }
.rule-time, .rule-columns { display: flex; flex-wrap: wrap; align-items: center; gap: 12px; }
.rule-time label { display: grid; gap: 6px; font-size: 15px; }
.rule-card button, .rule-card select, .rule-error button, .rule-save {
  min-height: 44px; padding: 0 14px; border: 1px solid #a9becf; border-radius: 8px; background: #fff; color: #17334d; font-size: 16px;
}
.rule-card button, .rule-error button, .rule-save { cursor: pointer; }
.rule-card button[aria-pressed="true"] { border-color: #2d65c7; background: #eaf1ff; color: #234e97; font-weight: 700; }
.rule-save { min-width: 120px; background: #2d65c7; border-color: #2d65c7; color: #fff; font-weight: 700; }
.rule-card button:disabled, .rule-save:disabled { opacity: .6; cursor: default; }
.rule-status { margin-top: 8px; color: #14705c; font-size: 15px; }
.rule-error { margin-top: 8px; color: #a22525; font-size: 15px; }
</style>
