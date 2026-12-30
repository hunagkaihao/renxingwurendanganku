<template>
  <div class="sample-retention-page sample-workflow" @click="closeKeyboard" @keydown.esc="closeKeyboard">
    <header class="workflow-header">
      <h1>{{ operation }}</h1>
      <div>
        <span>{{ userName }}</span>
        <button v-if="canAdjustInventory" type="button" :disabled="wmsOnly || submitting || doorPending"
          @click="openManualCabinetDoor">开柜门</button>
        <button v-if="canAdjustInventory" type="button" :disabled="submitting || doorPending" @click="openManualInventory">物料补录</button>
        <button type="button" @click="returnHome">返回首页</button>
      </div>
    </header>
    <main class="workflow-content">
      <p v-if="wmsOnly" class="workflow-info">当前可查看任务和库存，设备操作已停用。</p>
      <section class="sample-progress" :aria-label="operation + '进度'">
        <header><h2>{{ operation }}进度</h2><span data-testid="task-status" role="status">{{ progressSummary }}</span></header>
        <div class="sample-progress-scroll">
          <ol class="sample-progress-list">
            <li v-for="(step, index) in steps" :key="step.title"
              :class="{ 'is-complete': currentStep >= 0 && index < currentStep, 'is-current': index === currentStep }"
              :aria-current="index === currentStep ? 'step' : undefined">
              <span class="sample-progress-icon"><Icon :type="currentStep > index ? 'md-checkmark' : step.icon" size="25" /></span>
              <strong>{{ step.title }}</strong><small>{{ stepCaption(index) }}</small>
            </li>
          </ol>
        </div>
      </section>

      <section class="workflow-panel">
        <h2>{{ direction === 'in' ? '扫码留样' : '选择取样样品' }}</h2>
        <form class="sample-submit-form" @submit.prevent="submit">
          <div class="workflow-form sample-submit-fields">
            <label v-if="direction === 'in'">留样柜门（选填）
              <select id="sample-in-station" v-model="stationCode" :disabled="submitting || wmsOnly">
                <option value="">自动分配</option>
                <option v-for="window in configuredStationWindows" :key="window.code" :value="window.code">
                  {{ window.number }} 号窗口（{{ window.code }}）
                </option>
              </select>
            </label>
            <label v-if="direction === 'in'">留样类型
              <select v-model="inboundCellModel" :disabled="submitting || wmsOnly">
                <option value="">智慧实验室校验</option>
                <option value="ML">膜料</option>
                <option value="LL">粒料</option>
              </select>
            </label>
            <div class="barcode-field">
              <label for="sample-barcode">完整物料条码</label>
              <div class="barcode-input" :class="{ 'has-clear-button': direction === 'in' && barcode }">
                <input id="sample-barcode" ref="barcode" :value="barcode" autocomplete="off" autocapitalize="off"
                  autocorrect="off" :spellcheck="false" :disabled="submitting || wmsOnly"
                  @input="readBarcodeInput" @click.stop="keyboardField = 'barcode'" @keydown.enter="submitScannedBarcode"
                  :placeholder="direction === 'in' ? '请扫描或输入完整实物条码' : '扫描条码，或在下方选择在库样品'" />
                <button v-if="direction === 'in' && barcode" type="button" class="clear-barcode-button"
                  aria-label="清空物料条码" :disabled="submitting || wmsOnly" @click.stop="clearBarcode">
                  <Icon type="md-close" size="20" aria-hidden="true" />
                </button>
              </div>
            </div>
            <label v-if="direction === 'out'">库位（选填，列-面-层-节-位）
              <input id="sample-cell" ref="cellCode" v-model="cellCode" autocomplete="off" :disabled="submitting || wmsOnly"
                @click.stop="keyboardField = 'cellCode'" placeholder="例如 1-2-3-1-2" />
            </label>
            <label v-if="direction === 'out'">取样窗口（选填）
              <select id="sample-out-station" v-model="stationCode" :disabled="submitting || wmsOnly">
                <option value="">自动分配</option>
                <option v-for="window in configuredStationWindows" :key="window.code" :value="window.code">
                  {{ window.number }} 号窗口（{{ window.code }}）
                </option>
              </select>
            </label>
            <label class="priority-field">任务优先级
              <select v-model="taskPriority" :disabled="submitting || wmsOnly">
                <option value="normal">普通任务</option>
                <option value="urgent">紧急任务</option>
              </select>
            </label>
            <button type="submit" data-testid="submit-sample" :disabled="submitting || wmsOnly || !tasksFresh">
              {{ submitting ? '正在提交…' : (direction === 'in' ? '预约并开门' : '下发取样任务') }}
            </button>
          </div>
          <fieldset v-if="direction === 'in'" class="retention-rack" :disabled="submitting || wmsOnly">
            <legend>货架库位（选填）</legend>
            <div class="retention-rack-options">
              <label v-for="(label, index) in rackLocationLabels" :key="label">
                {{ label }}
                <select :value="inboundCellParts[index]" :disabled="index > 0 && !inboundCellParts[index - 1]"
                  @focus="closeKeyboard" @change="setRackLocationPart(index, $event)">
                  <option value="">{{ index === 0 ? '自动分配' : '请选择' + label }}</option>
                  <option v-for="part in rackLocationOptions[index]" :key="part" :value="part">
                    {{ index === 1 ? (rackFaceLabels[part] || part) : part }}
                  </option>
                </select>
              </label>
            </div>
          </fieldset>
        </form>
        <TerminalKeyboard v-if="keyboardField && keyboardField !== 'inventoryFilter'"
          :disabled="submitting || wmsOnly" @click.native.stop @type-key="typeKey" />
        <p class="workflow-hint">{{ direction === 'in' ? '已有预约时，扫码直接请求打开原柜门。现场留样可手选类型，也可由智慧实验室校验。放入样品并关好柜门后自动下发入库。' : '物料条码与库位至少填写一个；同时填写时必须对应同一实物。' }}</p>
        <p v-if="taskPriority === 'urgent'" class="workflow-hint">紧急任务将在当前执行任务结束后优先执行。</p>
        <p v-if="actionError" class="workflow-error" role="alert" data-testid="action-error">{{ actionError }}</p>
        <p v-if="notice" class="workflow-notice" role="status">{{ notice }}</p>
      </section>

      <section class="workflow-panel" aria-label="任务清单">
        <header class="workflow-section-title"><h2>{{ operation }}任务</h2><button type="button" :disabled="loading" @click="refresh">{{ loading ? '刷新中…' : '刷新任务' }}</button></header>
        <p v-if="readError" class="workflow-error" role="alert">{{ readError }} 当前显示上次查询结果，设备操作暂不可用。</p>
        <p v-if="refreshConfigError" class="workflow-hint" role="status">{{ refreshConfigError }}</p>
        <div v-if="tasks.length" class="workflow-table-scroll">
          <table><thead><tr><th>任务号</th><th>实物条码</th><th v-if="direction === 'in'">物料条码</th><th v-if="direction === 'in'">物料类型</th><th>状态</th><th>起点</th><th>终点</th><th>查看</th><th v-if="direction === 'in'">操作</th></tr></thead>
            <tbody><tr v-for="task in taskRows" :key="task.id" :class="{ 'workflow-selected': task.id === selectedTaskId }">
              <td>{{ task.id }}</td><td>{{ task.materialBarcode }}</td>
              <td v-if="direction === 'in'">{{ task.materialCode || '—' }}</td>
              <td v-if="direction === 'in'">{{ task.materialType === 'ML' ? '膜料' : task.materialType === 'LL' ? '粒料' : '—' }}</td>
              <td>{{ taskLabel(task) }}</td><td>{{ task.startCellCode || '待分配' }}</td><td>{{ task.endCellCode || '待分配' }}</td>
              <td><button type="button" :data-task-id="task.id" @click="selectTask(task)">查看进度</button></td>
              <td v-if="direction === 'in'" class="workflow-row-actions">
                <button v-if="canManuallyCreateDeposit(task)" type="button"
                  :disabled="wmsOnly || !tasksFresh || submitting || doorPending || !!manualDepositConfirmation || !!cancelDepositConfirmation"
                  @click="showManualDepositConfirmation(task)">手动创建留样任务</button>
                <button v-if="canCancelDeposit(task)" type="button" class="cancel-deposit-button"
                  :disabled="wmsOnly || !tasksFresh || submitting || doorPending || !!manualDepositConfirmation || !!cancelDepositConfirmation"
                  @click="showCancelDepositConfirmation(task)">取消任务</button>
              </td>
            </tr></tbody>
          </table>
        </div>
        <p v-else class="workflow-hint">{{ loading ? '正在读取任务…' : '暂无' + operation + '任务' }}</p>
        <div v-if="selectedTask" class="workflow-task-actions">
          <span>当前任务：{{ selectedTask.id }} · {{ selectedTask.materialBarcode }}</span>
          <button v-if="direction === 'in' && selectedTask.taskStatusString === 'WaitingExecute' && !selectedTask.sampleDepositPhase" type="button"
            :disabled="!canSelectCabinetTask(selectedTask)" @click="selectCabinetTask(selectedTask)">打开预约柜门</button>
          <button v-if="canOpenDoor" type="button" data-testid="open-task-door" :disabled="doorPending || submitting"
            @click="openDoor">{{ doorPending ? '正在发送…' : '请求打开当前任务柜门' }}</button>
        </div>
      </section>

      <section v-if="direction === 'out'" class="workflow-panel" aria-label="在库样品">
        <header class="workflow-section-title"><h2>在库样品</h2><span>共 {{ inventoryTotal }} 条</span></header>
        <form class="workflow-form" @submit.prevent="searchInventory">
          <label>按实物条码或库位筛选
            <input ref="inventoryFilter" v-model="inventoryFilter" @click.stop="keyboardField = 'inventoryFilter'" placeholder="输入实物条码、库位编码或名称" />
          </label>
          <button type="submit" :disabled="inventoryLoading">查询库存</button>
        </form>
        <TerminalKeyboard v-if="keyboardField === 'inventoryFilter'" @click.native.stop @type-key="typeKey" />
        <p v-if="inventoryError" class="workflow-error" role="alert">{{ inventoryError }}</p>
        <div class="workflow-table-scroll"><table><thead><tr><th>库位</th><th>样品名称</th><th>实物条码</th><th>物料编码</th><th>物料类型</th><th>有效期</th><th>剩余有效期</th><th>入库时间</th><th>选择</th></tr></thead>
          <tbody><tr v-for="cell in inventory" :key="cell.id"><td>{{ cell.cellCode }}</td><td>{{ cell.sampleName || '—' }}</td><td>{{ cell.materialBarcode }}</td><td>{{ cell.materialCode || '—' }}</td>
            <td>{{ cell.materialType === 'ML' ? '膜料' : cell.materialType === 'LL' ? '粒料' : cell.materialType || '—' }}</td>
            <td>{{ inventoryRetentionLabel(cell.retentionPeriod) }}</td>
            <td>{{ inventoryRemainingRetentionLabel(cell.remainingRetentionDays) }}</td><td>{{ cell.materialInDate || '—' }}</td>
            <td><button type="button" :data-inventory-id="cell.id" :disabled="!canChooseInventory(cell)" @click="chooseInventory(cell)">
              {{ findActiveSampleOut(cell.materialBarcode) ? '已有取样任务' : '选择取样' }}
            </button></td>
          </tr></tbody></table></div>
        <p v-if="!inventory.length && !inventoryLoading" class="workflow-hint">暂无符合条件的在库样品。</p>
        <div class="workflow-pagination"><button type="button" :disabled="inventoryPage <= 1 || inventoryLoading" @click="changeInventoryPage(-1)">上一页</button>
          <span>第 {{ inventoryPage }} 页</span><button type="button" :disabled="inventoryPage * 10 >= inventoryTotal || inventoryLoading" @click="changeInventoryPage(1)">下一页</button></div>
      </section>

      <section class="workflow-panel" aria-label="柜门任务">
        <p v-if="stationError" class="workflow-error" role="alert">{{ stationError }}</p>
        <sample-cabinets :operation="operation" :rows="stationWindowRows" :read-only="wmsOnly"
          :selected-task-id="selectedTaskId" :task-for-station="taskForStation" :can-select-task="canSelectCabinetTask"
          :can-check-reopen="canCheckSampleOutReopen"
          @select-task="selectCabinetTask" @check-reopen="checkSampleOutReopen" />
        <section v-if="!wmsOnly && otherStations.length" class="workflow-station-layer">
          <header class="workflow-section-title"><h3>其他已配置柜门</h3><span>{{ otherStations.length }} 个</span></header>
          <div class="workflow-stations"><button v-for="station in otherStations" :key="station.id" type="button"
            :disabled="!canSelectCabinetTask(taskForStation(station))" @click="selectCabinetTask(taskForStation(station))">
            <strong>{{ station.cellName || station.cellCode }}</strong><span>{{ station.cellCode }}</span>
            <small>{{ taskForStation(station) ? taskLabel(taskForStation(station)) : (station.runStatus === 'Enable' ? '当前无任务' : '暂不可用') }}</small>
          </button></div>
        </section>
      </section>
    </main>
    <Modal :value="!!sampleOutReopenConfirmation" title="确认重新打开取样柜门" :mask-closable="false" :closable="false"
      :transfer="false" @on-cancel="cancelSampleOutReopen">
      <template v-if="sampleOutReopenConfirmation">
        <p>柜门 {{ sampleOutReopenConfirmation.endCellCode }} 已关闭，检测到柜内仍有样品。</p>
        <dl class="reserved-door-details">
          <dt>取样任务</dt><dd>{{ sampleOutReopenConfirmation.id }}</dd>
          <dt>实物条码</dt><dd>{{ sampleOutReopenConfirmation.materialBarcode }}</dd>
        </dl>
        <p v-if="sampleOutReopenError" class="workflow-error" role="alert">{{ sampleOutReopenError }}</p>
      </template>
      <template slot="footer">
        <button type="button" class="reserved-door-cancel" :disabled="doorPending" @click="cancelSampleOutReopen">取消</button>
        <button type="button" class="reserved-door-confirm" :disabled="doorPending" @click="confirmSampleOutReopen">
          {{ doorPending ? '正在请求…' : '确认开门' }}
        </button>
      </template>
    </Modal>
    <Modal :value="!!reservedDoorConfirmation" title="确认打开预约柜门" :mask-closable="false" :closable="false"
      :transfer="false" @on-cancel="cancelReservedDoorOpen">
      <template v-if="reservedDoorConfirmation">
        <p>是否打开 {{ reservedDoorConfirmation.startCellCode }} 柜门？</p>
        <dl class="reserved-door-details">
          <dt>预约任务</dt><dd>{{ reservedDoorConfirmation.id }}</dd>
          <dt>物料条码</dt><dd>{{ reservedDoorConfirmation.materialBarcode }}</dd>
        </dl>
        <p v-if="reservedDoorError" class="workflow-error" role="alert">{{ reservedDoorError }}</p>
        <p v-else-if="!canConfirmReservedDoor && !doorPending" class="workflow-error" role="alert">预约状态已变化，请重新查看。</p>
      </template>
      <div slot="footer">
        <button type="button" :disabled="doorPending" @click="cancelReservedDoorOpen">取消</button>
        <button type="button" class="reserved-door-confirm" :disabled="!canConfirmReservedDoor" @click="confirmReservedDoorOpen">
          {{ doorPending ? '正在请求…' : '确认开门' }}
        </button>
      </div>
    </Modal>
    <Modal :value="!!cancelDepositConfirmation" title="取消留样任务" :mask-closable="false" :closable="false"
      :transfer="false" @on-cancel="closeCancelDepositConfirmation">
      <template v-if="cancelDepositConfirmation">
        <p>确认取消任务 {{ cancelDepositConfirmation.id }}（{{ cancelDepositConfirmation.materialBarcode }}）？</p>
        <p v-if="cancelDepositConfirmation.sampleDepositPhase === 'AwaitingClose'">请先取出样品，并关好 {{ cancelDepositConfirmation.startCellCode }} 柜门。</p>
        <p v-if="cancelDepositMessage" class="workflow-error" role="alert">{{ cancelDepositMessage }}</p>
      </template>
      <div slot="footer">
        <button type="button" :disabled="cancelDepositPending" @click="closeCancelDepositConfirmation">返回</button>
        <button type="button" class="cancel-deposit-button" :disabled="cancelDepositPending || !tasksFresh"
          @click="confirmCancelDeposit">{{ cancelDepositPending ? '正在取消…' : '确认取消任务' }}</button>
      </div>
    </Modal>
    <Modal :value="!!manualDepositConfirmation" title="手动创建留样任务" :mask-closable="false" :closable="false"
      :transfer="false" @on-cancel="cancelManualDeposit">
      <template v-if="manualDepositConfirmation">
        <dl class="reserved-door-details">
          <dt>预约任务</dt><dd>{{ manualDepositConfirmation.id }}</dd>
          <dt>物料条码</dt><dd>{{ manualDepositConfirmation.materialBarcode }}</dd>
          <dt>柜门</dt><dd>{{ manualDepositConfirmation.startCellCode }}</dd>
        </dl>
        <p>确认后立即检查关门到位和窗口有料信号，符合条件时下发入库。</p>
        <p v-if="manualDepositMessage" class="workflow-error" role="alert">{{ manualDepositMessage }}</p>
      </template>
      <div slot="footer">
        <button type="button" :disabled="manualDepositPending" @click="cancelManualDeposit">取消</button>
        <button type="button" class="reserved-door-confirm" :disabled="manualDepositPending || !tasksFresh"
          @click="confirmManualDeposit">{{ manualDepositPending ? '正在检查…' : '确认创建' }}</button>
      </div>
    </Modal>
  </div>
</template>

<script lang="ts">
import { Component, Prop, Watch } from 'vue-property-decorator';
import axios, { CancelTokenSource } from 'axios';
import Cookies from 'js-cookie';
import AbpBase from '../../lib/abpbase';
import Util from '../../lib/util';
import AppConsts from '../../lib/appconst';
import { handleSpeak } from '../../lib/speech';
import SampleCabinets from './stockin/sample-cabinets.vue';
import TerminalKeyboard from '../client/terminal-keyboard.vue';
import { typeTerminalKey } from '../../lib/terminal-keyboard';
import { isTerminalAdmin } from '../../lib/terminal-registration';
import { SampleTask, SampleCell, sampleBarcode, sampleTaskMatches, sampleTaskEnded,
  sampleTaskStep, sampleTaskLabel, readSampleTasks, readSampleTaskHistory, readSampleLocations, readSampleInventory,
  beginSampleDeposit, advanceSampleDeposit, cancelSampleDeposit, openReservedSampleDoor, dispatchSampleOut, authorizeSampleDoor, sampleWorkflowError, readRetentionRefreshInterval, readSamplingRefreshInterval,
  sampleWindowRows, rackLocations, rackOptions, selectedRackCode, readSampleOutDoorReopen, reopenSampleOutDoor } from '../../lib/sample-workflow';

/** 四个终端路由共用真实 WMS 流程，避免旧接口、柜门编号及进度逻辑分叉。 */
@Component({ components: { SampleCabinets, TerminalKeyboard } })
export default class SampleWorkflow extends AbpBase {
  /** 当前路由对应留样或取样。 */
  @Prop({ type: String, required: true }) direction!: 'in' | 'out';
  /** 沿用仅 WMS 模式的设备隔离，查询仍使用当前接口。 */
  wmsOnly = AppConsts.wmsOnly;
  /** 本次提交的优先级，任务受理后恢复普通。 */
  taskPriority: 'normal' | 'urgent' = 'normal';
  /** 原样保存扫码输入，仅提交时去除前后空白。 */
  barcode = '';
  /** 手选留样类型，空值表示由智慧实验室在提交时校验。 */
  inboundCellModel: 'ML' | 'LL' | '' = '';
  /** 可选出库库位编码，与条码同时填写时由服务端核对。 */
  cellCode = '';
  /** 点按的输入框，用于决定键盘显示位置及写入目标；空值表示已收起。 */
  keyboardField: 'barcode' | 'cellCode' | 'inventoryFilter' | null = null;
  /** 指定的实体柜门编码，留样为起点，取样为终点；留空时自动分配。 */
  stationCode = '';
  /** 货架库位的物理坐标顺序。 */
  rackLocationLabels = ['列', '面', '层', '节', '位'];
  /** 面号的展示文字，库位码仍使用原数字。 */
  rackFaceLabels: Record<string, string> = { '1': '1：左', '2': '2：右' };
  /** 留空自动分配，指定时按列、面、层、节、位逐段选择。 */
  inboundCellParts = ['', '', '', '', ''];
  /** 从 WMS 读取的空闲货架库位快照。 */
  rackCells: SampleCell[] = [];
  /** 当前方向的任务，包含近期已完成任务供核对。 */
  tasks: SampleTask[] = [];
  /** 选中 WMS 任务主键，不与设备编号混用。 */
  selectedTaskId: number | null = null;
  /** 任务清单最近一次读取是否成功，失败时保留上次数据但禁止设备操作。 */
  tasksFresh = false;
  /** 当前已成功提交、等待任务清单确认的完整条码。 */
  awaitingBarcode = '';
  /** 写请求互斥标记，避免扫码回车和按钮重复下单。 */
  submitting = false;
  /** 开门请求互斥标记。 */
  doorPending = false;
  /** 二次确认展示的预约快照，保留操作人点击时的柜门和条码。 */
  reservedDoorConfirmation: SampleTask | null = null;
  /** 确认弹窗内提示的开门失败原因。 */
  reservedDoorError = '';
  /** 待操作人确认的原取样任务和柜门快照。 */
  sampleOutReopenConfirmation: SampleTask | null = null;
  /** 确认时柜门状态变化或 WCS 拒绝开锁的反馈。 */
  sampleOutReopenError = '';
  /** 操作人手动确认时的预约快照。 */
  manualDepositConfirmation: SampleTask | null = null;
  /** 手动检查并下发的请求状态。 */
  manualDepositPending = false;
  /** 手动创建未下发时的反馈。 */
  manualDepositMessage = '';
  /** 等待取消确认的预约快照。 */
  cancelDepositConfirmation: SampleTask | null = null;
  /** 防止重复提交取消请求。 */
  cancelDepositPending = false;
  /** 取消请求未成功时在确认弹窗中展示的原因。 */
  cancelDepositMessage = '';
  /** 按预约合并自动检查与手动请求，避免重复并发下发。 */
  private depositRequests = new Map<number, Promise<SampleTask>>();
  /** 已发送开门授权的任务编号，防止重复点击。 */
  authorizedDoorIds: number[] = [];
  /** 任务清单加载标记。 */
  loading = false;
  /** 写操作错误，只在实际失败时展示。 */
  actionError = '';
  /** 查询失败提示，不自动退出登录。 */
  readError = '';
  /** 已受理操作提示，不把它当作设备完成状态。 */
  notice = '';
  /** 服务端配置的实际柜门清单。 */
  stations: SampleCell[] = [];
  /** 柜门清单读取错误。 */
  stationError = '';
  /** 当前库存页。 */
  inventory: SampleCell[] = [];
  /** 库存库位筛选条件。 */
  inventoryFilter = '';
  /** 库存页码，从 1 开始。 */
  inventoryPage = 1;
  /** 库存总条数。 */
  inventoryTotal = 0;
  /** 库存请求是否在执行。 */
  inventoryLoading = false;
  /** 库存读取错误，出现时禁止使用旧列表选择实物。 */
  inventoryError = '';
  /** 生命周期标记，离开页面后不再更新或安排轮询。 */
  private alive = false;
  /** 同一页面的请求取消令牌。 */
  private cancellation: CancelTokenSource | null = null;
  /** 递归定时器，只在上轮查询完成后启动。 */
  private pollTimer: any = null;
  /** 放料期间独立检查当前柜门，避免业务任务的低频轮询漏过开门。 */
  private depositTimer: any = null;
  /** 上次放料检查出错的任务编号，用于信号恢复时清除同一任务的提示。 */
  private depositErrorTaskId: number | null = null;
  /** 留样任务刷新间隔，单位毫秒；读取配置前或失败时默认 60 秒。 */
  retentionRefreshInterval = 60000;
  /** 取样任务刷新间隔，单位毫秒；读取配置前或失败时默认 60 秒。 */
  samplingRefreshInterval = 60000;
  /** 配置读取失败时告知用户当前使用默认间隔。 */
  refreshConfigError = '';
  /** 合并重复任务查询；写操作完成后会等待旧查询并重新读取。 */
  private taskRequest: Promise<void> | null = null;
  /** 取样页首次确认本次任务异常结束的时间，单位毫秒。 */
  private sampleOutExceptionSeenAt = new Map<number, number>();
  /** 库存请求序号，防止较慢的旧查询覆盖新的查询结果。 */
  private inventorySequence = 0;

  /** 当前操作名称。 */
  get operation() { return this.direction === 'in' ? '留样' : '取样'; }
  /** 有未结束的留样或取样任务时缩短刷新间隔，空闲时沿用 WMS 配置。 */
  get taskPollInterval(): number {
    const configuredInterval = this.direction === 'in' ? this.retentionRefreshInterval : this.samplingRefreshInterval;
    if (this.tasks.some(task => !sampleTaskEnded(task))) return Math.min(3000, configuredInterval);
    return this.direction === 'out' && this.tasks.some(task => task.taskStatusString === 'ExceptionComplete')
      ? Math.min(60000, configuredInterval) : configuredInterval;
  }
  /** 已登录会话的可读账号。 */
  get userName() { return this.$store.state.session.user ? this.$store.state.session.user.userName : ''; }

  /** 只在持有管理员会话的终端显示管理入口。 */
  get canAdjustInventory() {
    return !!Util.abp.auth.getToken() && isTerminalAdmin(this.$store.state.session.user);
  }

  /** 打开补录页，并记录当前流程作为返回入口。 */
  openManualInventory() {
    if (!this.canAdjustInventory || this.submitting || this.doorPending) return;
    this.$router.push({ name: 'manual-inventory', query: { from: this.$route.name, direction: this.direction } });
  }
  /** 打开管理员开柜门页，返回时回到当前留样或取样流程。 */
  openManualCabinetDoor() {
    if (!this.canAdjustInventory || this.wmsOnly || this.submitting || this.doorPending) return;
    this.$router.push({ name: 'manual-cabinet-door', query: { from: this.$route.name } });
  }
  /** 仅从实际任务集合取得当前任务。 */
  get selectedTask(): SampleTask | null { return this.tasks.find(task => task.id === this.selectedTaskId) || null; }
  /** 读取失败时不继续展示过期的完成进度。 */
  get currentStep() { return this.tasksFresh ? sampleTaskStep(this.selectedTask, this.direction) : -1; }
  /** 按已确认状态展示进度摘要。 */
  get progressSummary() {
    if (!this.tasksFresh) return this.readError ? '任务状态暂未确认' : '正在读取任务';
    return this.selectedTask ? '任务 ' + this.selectedTask.id + ' · ' + sampleTaskLabel(this.selectedTask) : '等待' + this.operation + '任务';
  }
  /** 保留全部活动任务及最近十条结束任务。 */
  get taskRows() { return this.tasks.filter(task => !sampleTaskEnded(task)).concat(this.tasks.filter(sampleTaskEnded).slice(0, 10)); }
  /** 开门必须有新鲜的活动任务，等待下发或异常任务不接受操作。 */
  get canOpenDoor() {
    const task = this.selectedTask;
    return !this.wmsOnly && this.tasksFresh && !!task && !sampleTaskEnded(task)
      && ['WaitingExecute', 'Error', 'Unknown'].indexOf(task.taskStatusString) < 0
      && this.authorizedDoorIds.indexOf(task.id) < 0;
  }
  /** 取样模式允许点击实体空闲柜门，实际开门条件由 WMS 和 PLC 复核。 */
  get canCheckSampleOutReopen() {
    return this.direction === 'out' && !this.wmsOnly && this.tasksFresh && this.alive &&
      !this.doorPending && !this.submitting && !this.sampleOutReopenConfirmation;
  }
  /** 步骤描述只表达业务阶段，不推测具体 PLC 动作完成。 */
  get steps() {
    return this.direction === 'in'
      ? [{ title: '扫码留样', icon: 'md-barcode' }, { title: '设备接单', icon: 'md-log-in' },
        { title: '入库执行', icon: 'ios-albums' }, { title: '等待完成', icon: 'md-download' }, { title: '留样完成', icon: 'ios-flag' }]
      : [{ title: '选择样品', icon: 'md-search' }, { title: '设备接单', icon: 'md-log-out' },
        { title: '出库执行', icon: 'ios-albums' }, { title: '柜门与完成确认', icon: 'md-open' }, { title: '取样完成', icon: 'ios-flag' }];
  }

  /** 步骤文案仅以当前服务端状态为依据。 */
  stepCaption(index: number) {
    if (this.currentStep < 0) return '等待状态确认';
    if (index < this.currentStep || (index === 4 && this.currentStep === 4)) return '已完成';
    return index === this.currentStep ? '当前阶段' : '待开始';
  }
  /** 模板使用的状态文案。 */
  taskLabel(task: SampleTask) { return sampleTaskLabel(task); }
  /** 实体槽位与精确门号绑定，未配置的槽位依然展示。 */
  get stationWindowRows() {
    return sampleWindowRows(this.stations);
  }
  /** 可指定的实体窗口，名称和顺序与下方窗口布局一致。 */
  get configuredStationWindows() {
    return this.stationWindowRows.reduce((windows, row) => windows.concat(row.left, row.right),
      [] as ReturnType<typeof sampleWindowRows>[number]['left']).filter(window => window.station !== null);
  }
  /** 将空闲库位按类型筛选，选项按数字展示，提交保留原库位码。 */
  get matchingRackLocations() {
    const model = this.inboundCellModel;
    return rackLocations(this.rackCells.filter(cell => !model || cell.cellModel === model));
  }
  /** 每段只显示与之前各段相符的空闲库位选项。 */
  get rackLocationOptions() {
    return rackOptions(this.matchingRackLocations, this.inboundCellParts);
  }
  /** 从完整的五段选择取得实际库位码。 */
  get inboundCellCode(): string {
    return selectedRackCode(this.matchingRackLocations, this.inboundCellParts);
  }
  /** 改变任意一段时清空后续各段。 */
  setRackLocationPart(index: number, event: Event) {
    const value = (event.currentTarget as HTMLSelectElement).value;
    this.inboundCellParts = this.inboundCellParts.map((part, offset) => offset < index ? part : offset === index ? value : '');
  }
  /** 额外或无法分类的柜门保留查看入口，避免布局调整隐藏真实活动任务。 */
  get otherStations() {
    const mapped = new Set(this.stationWindowRows.reduce((codes: string[], row) =>
      codes.concat(row.left.concat(row.right).map(window => window.code)), []));
    return this.stations.filter(station => !mapped.has(station.cellCode));
  }
  /** 选择任务只切换查看对象，不发送设备指令。 */
  selectTask(task: SampleTask | null) { if (task) this.selectedTaskId = task.id; }
  /** 柜门只关联当前方向的活动任务，不从视觉序号生成编码。 */
  taskForStation(station: SampleCell): SampleTask | null {
    return this.tasks.find(task => !sampleTaskEnded(task) &&
      (this.direction === 'in' ? task.startCellCode : task.endCellCode) === station.cellCode) || null;
  }
  /** 留样仅接受有实体柜门、尚待执行的有效预约，取样仍可查看柜门活动任务。 */
  canSelectCabinetTask(task: SampleTask | null): boolean {
    if (!task) return false;
    if (this.direction === 'out') return true;
    return !this.wmsOnly && this.tasksFresh && !this.submitting && !this.doorPending &&
      sampleTaskMatches(task, 'in') && task.taskStatusString === 'WaitingExecute' &&
      !!task.materialBarcode && /^120(?:0[1-9]|1\d|2[0-2])$/.test(task.startCellCode) &&
      (!task.sampleDepositPhase || task.sampleDepositPhase === 'AwaitingOpen');
  }
  /** 从最新任务中复核弹窗对应的预约、柜门和条码。 */
  get canConfirmReservedDoor(): boolean {
    const confirmation = this.reservedDoorConfirmation;
    if (!this.alive || this.direction !== 'in' || !confirmation) return false;
    const current = this.tasks.find(task => task.id === confirmation.id &&
      task.startCellCode === confirmation.startCellCode && task.materialBarcode === confirmation.materialBarcode);
    return this.canSelectCabinetTask(current || null);
  }
  /** 留样卡片打开确认弹窗，取样卡片只进入原有任务查看。 */
  selectCabinetTask(task: SampleTask | null) {
    if (!this.alive || !task || this.reservedDoorConfirmation || this.manualDepositConfirmation ||
      this.cancelDepositConfirmation || !this.canSelectCabinetTask(task)) return;
    this.selectTask(task);
    if (this.direction === 'in') {
      this.closeKeyboard();
      this.reservedDoorError = '';
      this.reservedDoorConfirmation = { ...task };
    }
  }
  /** 读取原取样和现场信号，符合条件时弹出二次确认。 */
  async checkSampleOutReopen(doorCode: string) {
    if (!this.canCheckSampleOutReopen) return;
    this.doorPending = true;
    this.stationError = '';
    this.sampleOutReopenError = '';
    try {
      const task = await readSampleOutDoorReopen(doorCode, this.cancellation!.token);
      if (this.alive) this.sampleOutReopenConfirmation = task;
    } catch (error) {
      if (this.alive && !axios.isCancel(error)) this.stationError = sampleWorkflowError(error);
    } finally {
      if (this.alive) this.doorPending = false;
    }
  }
  /** 关闭重开确认，保留原取样记录。 */
  cancelSampleOutReopen() {
    if (!this.doorPending) this.sampleOutReopenConfirmation = null;
  }
  /** 用户确认后只请求原柜门开锁，等待设备动作。 */
  async confirmSampleOutReopen() {
    const task = this.sampleOutReopenConfirmation;
    if (!task || !this.alive || this.doorPending) return;
    this.doorPending = true;
    this.sampleOutReopenError = '';
    try {
      await reopenSampleOutDoor(task.id, task.endCellCode, this.cancellation!.token);
      if (!this.alive) return;
      this.sampleOutReopenConfirmation = null;
      this.notice = '柜门 ' + task.endCellCode + ' 开门请求已发送，请等待柜门打开。';
    } catch (error) {
      if (this.alive && !axios.isCancel(error)) this.sampleOutReopenError = sampleWorkflowError(error);
    } finally {
      if (this.alive) this.doorPending = false;
    }
  }
  /** 取消二次确认，保留现有预约状态。 */
  cancelReservedDoorOpen() {
    if (this.doorPending) return;
    this.reservedDoorConfirmation = null;
    this.reservedDoorError = '';
  }
  /** 仅在二次确认成功后下发开门请求，设备是否开启由后续轮询确认。 */
  async confirmReservedDoorOpen() {
    const confirmation = this.reservedDoorConfirmation;
    if (!confirmation || !this.canConfirmReservedDoor) return;
    this.doorPending = true;
    this.reservedDoorError = '';
    try {
      const updated = await openReservedSampleDoor(confirmation.id, confirmation.startCellCode, this.cancellation!.token);
      if (!this.alive) return;
      this.tasks = this.tasks.map(task => task.id === updated.id ? this.withDepositMaterial(updated, task) : task);
      this.selectedTaskId = updated.id;
      this.reservedDoorConfirmation = null;
      this.notice = '柜门 ' + updated.startCellCode + ' 开门请求已发送，等待设备确认。';
      await this.loadTasks(true);
    } catch (error) {
      if (this.alive && !axios.isCancel(error)) this.reservedDoorError = sampleWorkflowError(error);
    } finally { if (this.alive) this.doorPending = false; }
  }
  /** 先等待正在执行的查询；写请求后强制再读一次，避免使用写入前的快照。 */
  async loadTasks(afterMutation = false) {
    if (this.taskRequest) { await this.taskRequest; if (!afterMutation) return; }
    if (!this.alive) return;
    this.loading = true;
    this.taskRequest = (async () => {
      try {
        const tasks = await readSampleTasks(this.cancellation!.token);
        if (!this.alive) return;
        const previous = this.tasks;
        const selected = this.selectedTask;
        const trackedBarcode = this.awaitingBarcode || (selected &&
          (this.direction !== 'out' || selected.taskStatusString !== 'ExceptionComplete') && selected.materialBarcode);
        const trackedId = this.awaitingBarcode && this.direction === 'in' ? null : this.selectedTaskId;
        if (trackedBarcode && !tasks.some(task => task.materialBarcode === trackedBarcode &&
          (!trackedId || task.id === trackedId) && sampleTaskMatches(task, this.direction))) {
          const history = await readSampleTaskHistory(trackedBarcode, this.cancellation!.token);
          if (!this.alive) return;
          const matched = history.filter(task => (!trackedId || task.id === trackedId) && sampleTaskMatches(task, this.direction));
          if (!matched.length) throw new Error('当前任务暂未查到，请刷新或在 WMS 中核对结果。');
          tasks.push(...matched);
        }
        // 只保留已从服务端确认的近期结束记录；清单中消失本身不代表完成。
        const byId = new Map<number, SampleTask>();
        previous.filter(sampleTaskEnded).slice(0, 10).forEach(task => byId.set(task.id, task));
        tasks.filter(task => sampleTaskMatches(task, this.direction)).forEach(task => byId.set(task.id, task));
        const sortedTasks = Array.from(byId.values()).sort((a, b) => b.id - a.id);
        this.tasks = this.direction === 'out' ? this.hideOldSampleOutExceptions(sortedTasks, previous) : sortedTasks;
        this.tasksFresh = true; this.readError = '';
        const accepted = this.awaitingBarcode && this.tasks.find(task => task.materialBarcode === this.awaitingBarcode);
        if (accepted) { this.selectedTaskId = accepted.id; this.awaitingBarcode = ''; }
        else if (!this.selectedTask) {
          const active = this.tasks.find(task => !sampleTaskEnded(task));
          this.selectedTaskId = active ? active.id : null;
        }
        // 出库真正结束后重新读取库存，避免仍可选择已经取出的旧实物。
        if (this.direction === 'out' && this.tasks.some(task => task.taskStatusString === 'Complete' &&
          previous.some(old => old.id === task.id && old.taskStatusString !== 'Complete'))) await this.loadInventory();
      } catch (error) {
        if (this.alive && !axios.isCancel(error)) { this.tasksFresh = false; this.readError = sampleWorkflowError(error); }
      }
    })();
    try { await this.taskRequest; } finally { this.taskRequest = null; if (this.alive) this.loading = false; }
  }
  /** 仅短暂保留本页跟踪到的取样异常，方便查看刚结束的任务。 */
  private hideOldSampleOutExceptions(tasks: SampleTask[], previous: SampleTask[]): SampleTask[] {
    const now = Date.now();
    const trackedIds = new Set(previous.filter(task => !sampleTaskEnded(task) || task.id === this.selectedTaskId)
      .map(task => task.id));
    const recent = new Map<number, number>();
    const visible = tasks.filter(task => {
      if (task.taskStatusString !== 'ExceptionComplete') return true;

      const firstSeen = this.sampleOutExceptionSeenAt.get(task.id);
      if (firstSeen === undefined && !trackedIds.has(task.id)) return false;
      const seenAt = firstSeen === undefined ? now : firstSeen;
      if (now - seenAt >= 60000) return false;

      recent.set(task.id, seenAt);
      return true;
    });
    this.sampleOutExceptionSeenAt = recent;
    return visible;
  }
  /** 读取实际柜门清单，失败不会退回硬编码设备编号。 */
  async loadStations() {
    try {
      const { stations, rackCells } = await readSampleLocations(this.cancellation!.token);
      if (this.alive) { this.stations = stations; this.rackCells = rackCells; this.stationError = ''; }
    } catch (error) { if (this.alive && !axios.isCancel(error)) this.stationError = sampleWorkflowError(error); }
  }
  /** 每次查询完成后再安排下一次，保持单次任务轮询。 */
  async poll() {
    await this.loadTasks();
    if (this.alive) this.scheduleTaskPoll();
  }
  /** 活动任务出现或结束时，及时按新间隔重排已有定时器。 */
  @Watch('taskPollInterval')
  onTaskPollIntervalChanged() {
    if (this.alive && this.pollTimer !== null) this.scheduleTaskPoll();
  }
  /** 定时器触发后清空自身标记，查询期间由 poll 安排下一轮。 */
  private scheduleTaskPoll() {
    clearTimeout(this.pollTimer);
    this.pollTimer = setTimeout(() => {
      this.pollTimer = null;
      this.poll();
    }, this.taskPollInterval);
  }
  /** 已观察到开门的待执行预约可以手动触发复查。 */
  canManuallyCreateDeposit(task: SampleTask): boolean {
    return this.direction === 'in' && task.taskStatusString === 'WaitingExecute' && task.sampleDepositPhase === 'AwaitingClose';
  }
  /** 只为未下发且没有正在确认开门的留样预约提供取消入口。 */
  canCancelDeposit(task: SampleTask): boolean {
    return this.direction === 'in' && task.taskStatusString === 'WaitingExecute' &&
      (!task.sampleDepositPhase || task.sampleDepositPhase === 'AwaitingClose');
  }
  /** 在确认弹窗中展示本次要取消的预约，暂缓该任务的本页自动检查。 */
  showCancelDepositConfirmation(task: SampleTask) {
    if (!this.alive || this.wmsOnly || !this.tasksFresh || this.submitting || this.doorPending ||
      this.reservedDoorConfirmation || this.manualDepositConfirmation || this.cancelDepositConfirmation || !this.canCancelDeposit(task)) return;
    this.closeKeyboard();
    this.cancelDepositMessage = '';
    this.cancelDepositConfirmation = { ...task };
  }
  /** 返回任务列表并恢复该预约的自动检查。 */
  closeCancelDepositConfirmation() {
    if (!this.cancelDepositPending) this.cancelDepositConfirmation = null;
  }
  /** 确认后由 WMS 核验并取消，收到取消状态后更新任务列表。 */
  async confirmCancelDeposit() {
    const confirmation = this.cancelDepositConfirmation;
    if (!this.alive || this.wmsOnly || !this.tasksFresh || this.cancelDepositPending || !confirmation) return;
    const current = this.tasks.find(task => task.id === confirmation.id);
    if (!current || !this.canCancelDeposit(current)) {
      this.cancelDepositMessage = '任务状态已变化，请重新查看。';
      return;
    }
    this.cancelDepositPending = true;
    this.cancelDepositMessage = '';
    try {
      const updated = await cancelSampleDeposit(confirmation.id, this.cancellation!.token);
      if (!this.alive) return;
      if (updated.taskStatusString !== 'Cancel') throw new Error('WMS 未确认任务已取消，请刷新核对。');
      this.tasks = this.tasks.map(task => task.id === updated.id ? this.withDepositMaterial(updated, task) : task);
      this.selectedTaskId = updated.id;
      this.actionError = '';
      this.notice = '留样任务 ' + updated.id + ' 已取消。';
      this.cancelDepositConfirmation = null;
      await this.refresh();
    } catch (error) {
      if (this.alive && !axios.isCancel(error)) this.cancelDepositMessage = sampleWorkflowError(error);
    } finally {
      if (this.alive) this.cancelDepositPending = false;
    }
  }
  /** 展示将要下发的预约、条码和柜门。 */
  showManualDepositConfirmation(task: SampleTask) {
    if (!this.alive || this.wmsOnly || !this.tasksFresh || this.submitting || this.doorPending ||
      this.reservedDoorConfirmation || this.manualDepositConfirmation || this.cancelDepositConfirmation || !this.canManuallyCreateDeposit(task)) return;
    this.selectedTaskId = task.id;
    this.closeKeyboard();
    this.manualDepositMessage = '';
    this.manualDepositConfirmation = { ...task };
  }
  /** 关闭确认弹窗，保留预约和自动轮询。 */
  cancelManualDeposit() {
    if (!this.manualDepositPending) this.manualDepositConfirmation = null;
  }
  /** 复用自动下发的服务端校验，直接检查当前预约的 PLC 反馈。 */
  async confirmManualDeposit() {
    const confirmation = this.manualDepositConfirmation;
    if (!this.alive || this.wmsOnly || !this.tasksFresh || !confirmation || this.manualDepositPending) return;
    const current = this.tasks.find(task => task.id === confirmation.id &&
      task.startCellCode === confirmation.startCellCode && task.materialBarcode === confirmation.materialBarcode);
    if (!current || !this.canManuallyCreateDeposit(current)) {
      this.manualDepositMessage = '预约状态已变化，请重新查看任务。';
      return;
    }
    this.manualDepositPending = true;
    this.manualDepositMessage = '';
    try {
      const task = await this.requestDepositAdvance(current.id, true);
      if (!this.alive) return;
      if (task.taskStatusString === 'WaitingExecute') {
        this.manualDepositMessage = task.sampleDepositDoorClosed === false ? '柜门未关到位，请关好柜门。' :
          task.sampleDepositHasArchive === false ? '窗口传感器未检测到样品，任务未下发。' : '设备信号待确认，任务未下发。';
      } else {
        this.manualDepositConfirmation = null;
        this.notice = '留样任务 ' + task.id + ' · ' + sampleTaskLabel(task);
      }
    } catch (error) {
      if (this.alive && !axios.isCancel(error)) this.manualDepositMessage = sampleWorkflowError(error);
    } finally {
      if (this.alive) this.manualDepositPending = false;
    }
  }
  /** 同一预约串行检查。手动确认等待在途检查后再发送明确的确认请求。 */
  private async requestDepositAdvance(taskId: number, manualConfirmation = false): Promise<SampleTask> {
    const running = this.depositRequests.get(taskId);
    if (running) {
      const checked = await running;
      if (!manualConfirmation || !this.alive || !this.canManuallyCreateDeposit(checked)) return checked;
    }
    const request = advanceSampleDeposit(taskId, this.cancellation!.token, manualConfirmation);
    this.depositRequests.set(taskId, request);
    try {
      const updated = await request;
      if (this.alive) this.tasks = this.tasks.map(item => item.id === updated.id && item.taskStatusString !== 'Cancel'
        ? this.withDepositMaterial(updated, item) : item);
      return updated;
    } finally {
      this.depositRequests.delete(taskId);
    }
  }
  /** 检查所有正在放料的预约，切换查看对象不影响其他柜门的自动下发。 */
  async checkDeposit() {
    const pending = this.tasks.filter(task => task.taskStatusString === 'WaitingExecute' &&
      (task.sampleDepositPhase === 'AwaitingOpen' || task.sampleDepositPhase === 'AwaitingClose'));
    for (const task of pending) {
      if (!this.alive || this.submitting || this.doorPending) break;
      if (task.id === (this.cancelDepositConfirmation && this.cancelDepositConfirmation.id)) continue;
      try {
        const updated = await this.requestDepositAdvance(task.id);
        if (!this.alive) return;
        if (this.selectedTaskId === updated.id) {
          if (this.depositErrorTaskId === task.id) {
            this.depositErrorTaskId = null;
            this.actionError = '';
          }
          if (updated.taskStatusString !== 'WaitingExecute') this.notice = '留样入库任务已下发，正在等待设备执行。';
          else if (updated.sampleDepositPhase === 'AwaitingClose' && updated.sampleDepositDoorClosed === true &&
            updated.sampleDepositHasArchive === false) {
            this.notice = '柜门 ' + updated.startCellCode + ' 已关到位，窗口传感器未检测到样品，等待有料信号。';
          }
          else if (updated.sampleDepositPhase === 'AwaitingClose' && updated.sampleDepositHasArchive === true &&
            updated.sampleDepositDoorClosed === false) {
            this.notice = '柜门 ' + updated.startCellCode + ' 已检测到样品，等待关门到位。';
          }
          else if (updated.sampleDepositPhase === 'AwaitingClose') this.notice = '请将样品放入 ' + updated.startCellCode + ' 柜门并关好。';
          else this.notice = '已预约柜门 ' + updated.startCellCode + '，等待柜门打开。';
        }
      } catch (error) {
        if (this.alive && this.selectedTaskId === task.id && !axios.isCancel(error)) {
          this.depositErrorTaskId = task.id;
          this.actionError = sampleWorkflowError(error);
        }
      }
    }
    if (this.alive) this.depositTimer = setTimeout(() => this.checkDeposit(), 1000);
  }
  /** 按留样或取样方向读取服务端间隔；失败使用默认值，离开页面后不再启动轮询。 */
  async startPolling() {
    try {
      const interval = await (this.direction === 'in'
        ? readRetentionRefreshInterval(this.cancellation!.token)
        : readSamplingRefreshInterval(this.cancellation!.token));
      if (!this.alive) return;
      if (this.direction === 'in') this.retentionRefreshInterval = interval;
      else this.samplingRefreshInterval = interval;
    } catch (error) {
      if (!this.alive || axios.isCancel(error)) return;
      this.refreshConfigError = '刷新间隔配置读取失败，暂按默认 60 秒刷新。';
    }
    if (this.alive) this.poll();
  }
  /** 单条操作响应缺少物料信息时，保留列表已查询到的值。 */
  withDepositMaterial(updated: SampleTask, current: SampleTask): SampleTask {
    return {
      ...updated,
      materialCode: updated.materialCode || current.materialCode,
      materialType: updated.materialType || current.materialType
    };
  }
  /** 手动刷新保留用户所选任务，不把查询失败当作身份失效。 */
  async refresh() { await Promise.all([this.loadTasks(true), this.loadStations()]); }
  /** 直接同步输入框收到的原始字符，不依赖 Vue v-model 的输入法组合事件。 */
  readBarcodeInput(event: Event) {
    const input = event.currentTarget as HTMLInputElement;
    this.barcode = input.value;
  }
  /** 清空留样条码并恢复输入焦点，便于直接重新扫码。 */
  clearBarcode() {
    if (this.submitting || this.wmsOnly) return;
    this.barcode = '';
    const input = this.$refs.barcode as HTMLInputElement | undefined;
    if (input) input.focus();
  }
  /** 扫码回车时读取输入框的最终值，再使用当前所选柜门提交留样。 */
  async submitScannedBarcode(event: KeyboardEvent) {
    if (this.direction !== 'in' || event.isComposing) return;
    event.preventDefault();
    const input = event.currentTarget as HTMLInputElement | null;
    if (input) this.barcode = input.value;
    if (event.repeat || !sampleBarcode(this.barcode)) return;
    await this.submit();
  }
  /** 只发送一次业务写请求，成功后查询真实任务；失败时不推进阶段。 */
  async submit() {
    if (this.submitting || this.doorPending || this.reservedDoorConfirmation || this.manualDepositConfirmation || this.cancelDepositConfirmation ||
      this.wmsOnly || !this.tasksFresh || !this.alive) return;
    this.submitting = true; this.actionError = ''; this.notice = '';
    const barcode = sampleBarcode(this.barcode);
    const isUrgent = this.taskPriority === 'urgent';
    let reservationRequested = false;
    try {
      const duplicate = this.direction === 'out' ? this.findActiveSampleOut(barcode, this.cellCode) :
        this.tasks.find(task => !sampleTaskEnded(task) && task.taskStatusString !== 'WaitingExecute' && task.materialBarcode === barcode);
      if (duplicate) { this.selectedTaskId = duplicate.id; throw new Error('该样品已有未结束的任务，请查看进度。'); }
      if (this.direction === 'in') {
        if (!barcode) throw new Error('请扫描或输入完整物料条码。');
        if (this.inboundCellParts[0] && !this.inboundCellCode)
          throw new Error('请选择完整且符合留样类型的货架库位，或将列切换为自动分配。');
        reservationRequested = true;
        const task = await beginSampleDeposit(this.barcode, this.inboundCellModel, this.stationCode, this.inboundCellCode, this.cancellation!.token, isUrgent);
        if (!this.alive) return;
        this.tasks = [task, ...this.tasks.filter(item => item.id !== task.id)];
        this.selectedTaskId = task.id;
        this.notice = '已预约柜门 ' + task.startCellCode + '，等待柜门打开。';
      }
      else {
        const task = await dispatchSampleOut(barcode, this.cellCode, this.cancellation!.token, this.stationCode, isUrgent);
        if (!this.alive) return;
        this.tasks = [task, ...this.tasks.filter(item => item.id !== task.id)];
        this.selectedTaskId = task.id;
        this.awaitingBarcode = task.materialBarcode;
        this.barcode = '';
        this.cellCode = '';
      }
      if (!this.alive) return;
      this.stationCode = '';
      this.taskPriority = 'normal';
      if (this.direction === 'in') {
        this.awaitingBarcode = barcode;
        this.barcode = '';
        this.inboundCellModel = '';
        this.inboundCellParts = ['', '', '', '', ''];
      } else this.notice = this.operation + '任务已受理，正在读取实际进度。';
      await this.loadTasks(true);
      if (this.direction === 'out' && this.alive) await this.loadInventory();
    } catch (error) {
      if (this.alive && !axios.isCancel(error)) this.actionError = sampleWorkflowError(error);
    } finally {
      if (this.alive) {
        this.submitting = false;
        if (reservationRequested) this.$nextTick(() => {
          if (!this.alive || this.reservedDoorConfirmation || this.manualDepositConfirmation || this.cancelDepositConfirmation) return;
          const barcodeInput = this.$refs.barcode as HTMLInputElement | undefined;
          if (barcodeInput && !barcodeInput.disabled) barcodeInput.focus();
        });
      }
    }
  }
  /** 显式按所选任务授权开门，响应成功后仍等待真实状态，不自行设置“已打开”。 */
  async openDoor() {
    if (!this.canOpenDoor || this.doorPending || this.submitting || !this.selectedTask) return;
    const taskId = this.selectedTask.id;
    this.doorPending = true; this.actionError = '';
    try {
      await authorizeSampleDoor(taskId, this.cancellation!.token);
      if (!this.alive) return;
      this.authorizedDoorIds.push(taskId);
      this.notice = '柜门操作请求已发送，请以实际设备状态为准。';
      await this.loadTasks(true);
    } catch (error) { if (this.alive && !axios.isCancel(error)) this.actionError = sampleWorkflowError(error); }
    finally { if (this.alive) this.doorPending = false; }
  }
  /** 用完整条码匹配未结束的取样任务；仅输入库位时匹配任务起点。 */
  findActiveSampleOut(barcode: string, cellCode = ''): SampleTask | undefined {
    const code = sampleBarcode(barcode);
    const location = cellCode.trim();
    if (!code && !location) return undefined;
    return this.tasks.find(task => sampleTaskMatches(task, 'out') && !sampleTaskEnded(task) &&
      (code ? task.materialBarcode === code : task.startCellCode === location));
  }
  /** 数字有效期按天显示，保留历史记录中已带单位的值。 */
  inventoryRetentionLabel(retentionPeriod?: string): string {
    const value = (retentionPeriod || '').trim();
    if (!value) return '—';
    if (!/^\d+$/.test(value)) return value;
    return Number(value) > 0 ? value + ' 天' : '—';
  }

  /** 显示库存查询返回的剩余天数，区分已到期和资料缺失。 */
  inventoryRemainingRetentionLabel(days?: number | null): string {
    if (days === undefined || days === null) return '—';
    return days === 0 ? '已到期' : days + ' 天';
  }

  /** 任务清单可用且该样品没有未结束的取样任务时才可选择。 */
  canChooseInventory(cell: SampleCell): boolean {
    return !this.wmsOnly && this.tasksFresh && !this.submitting && !this.inventoryError &&
      !!sampleBarcode(cell.materialBarcode) && !this.findActiveSampleOut(cell.materialBarcode);
  }
  /** 从可选库存行复制完整条码及真实库位。 */
  chooseInventory(cell: SampleCell) {
    if (!this.canChooseInventory(cell)) return;
    this.barcode = cell.materialBarcode; this.cellCode = cell.cellCode; this.actionError = '';
  }
  /** 点按输入框及键盘之外的区域，或按 Escape 时收起键盘。 */
  closeKeyboard() {
    this.keyboardField = null;
  }
  /** 触屏按键走原输入事件，使扫码和虚拟输入共用表单逻辑。 */
  typeKey(key?: string) {
    const input = this.keyboardField && this.$refs[this.keyboardField] as HTMLInputElement | undefined;
    if (input) typeTerminalKey(input, key);
  }
  /** 并发库存请求只允许最新序号更新结果。 */
  async loadInventory() {
    const sequence = ++this.inventorySequence;
    this.inventoryLoading = true;
    try {
      const page = await readSampleInventory(this.inventoryFilter, this.inventoryPage, this.cancellation!.token);
      if (this.alive && sequence === this.inventorySequence) {
        this.inventory = page.items; this.inventoryTotal = page.totalCount; this.inventoryError = '';
      }
    } catch (error) {
      if (this.alive && sequence === this.inventorySequence && !axios.isCancel(error)) this.inventoryError = sampleWorkflowError(error);
    } finally { if (this.alive && sequence === this.inventorySequence) this.inventoryLoading = false; }
  }
  /** 新筛选从第一页开始。 */
  async searchInventory() { this.inventoryPage = 1; await this.loadInventory(); }
  /** 库存分页由已知总数约束。 */
  async changeInventoryPage(offset: number) {
    if (this.inventoryLoading || this.inventoryPage + offset < 1 || (offset > 0 && this.inventoryPage * 10 >= this.inventoryTotal)) return;
    this.inventoryPage += offset; await this.loadInventory();
  }
  /** 返回首页清除当前终端登录凭据，下次业务仍需重新验证。 */
  returnHome() {
    this.$store.commit('app/logout', this); Util.abp.auth.clearToken();
    Cookies.set('facing', '0'); Cookies.set('locking', '0'); Cookies.set('userId', '0');
    this.$router.push({ path: '/' });
  }
  /** 注册可取消查询并启动顺序轮询。 */
  created() {
    this.alive = true; this.cancellation = axios.CancelToken.source();
    this.startPolling(); this.loadStations();
    if (this.direction === 'in' && !this.wmsOnly) this.checkDeposit();
    if (this.direction === 'out') this.loadInventory();
  }
  /** 业务页面绘制后播报进入提示，再按需聚焦条码。 */
  mounted() {
    this.$nextTick(() => {
      window.requestAnimationFrame(() => {
        if (!this.alive) return;
        handleSpeak(this.direction === 'in' ? '已进入留样页面。' : '已进入取样页面。');
        const active = document.activeElement;
        if (active && active !== document.body && active !== document.documentElement) return;

        const barcodeInput = this.$refs.barcode as HTMLInputElement | undefined;
        if (barcodeInput && !barcodeInput.disabled) barcodeInput.focus();
      });
    });
  }
  /** 取消迟到响应及定时器，避免离开页面后继续轮询或改变任务展示。 */
  beforeDestroy() {
    this.alive = false; clearTimeout(this.pollTimer); clearTimeout(this.depositTimer); this.inventorySequence++;
    if (this.cancellation) this.cancellation.cancel('已离开样品业务页面');
  }
}
</script>

<style lang="less">
@import './stockin/sample-retention.less';
</style>
<style scoped lang="less">
.sample-workflow { color: #2b405e; }
.workflow-header { display: flex; align-items: center; justify-content: space-between; gap: 16px; padding: 14px 28px; background: #205fa9; color: #fff; }
.workflow-header h1 { font-size: 26px; }.workflow-header > div { display: flex; align-items: center; gap: 18px; }
.workflow-content { max-width: 1540px; margin: auto; padding: 20px; display: grid; gap: 18px; }
.workflow-content .sample-progress { margin-top: 0; }
.workflow-panel { padding: 20px 24px; border: 1px solid #aab9cc; border-radius: 16px; background: #f7f9fc; min-width: 0; }
.workflow-panel h2 { margin-bottom: 12px; font-size: 20px; }.workflow-section-title { display: flex; justify-content: space-between; align-items: center; gap: 12px; }
.workflow-form { display: flex; align-items: flex-end; flex-wrap: wrap; gap: 16px; }.workflow-form label { display: grid; gap: 7px; flex: 1 1 260px; }
.sample-submit-form { display: grid; grid-template-columns: minmax(0, 1fr); gap: 16px; }
.sample-submit-fields > label { flex: 1 1 172px; min-width: 0; }
.sample-submit-fields > .barcode-field { flex: 2 1 290px; }
.sample-submit-fields > .priority-field { flex: 1 1 135px; }
.sample-submit-fields > button { min-height: 46px; white-space: nowrap; }
.retention-rack { min-width: 0; margin: 0; padding: 0; border: 0; }
.retention-rack legend { margin-bottom: 8px; }
.retention-rack-options { display: grid; grid-template-columns: repeat(auto-fit, minmax(112px, 1fr)); gap: 12px; }
.retention-rack-options label { display: grid; gap: 7px; min-width: 0; }
input, select { width: 100%; min-height: 46px; padding: 10px 12px; border: 1px solid #8ca3be; border-radius: 8px; font: inherit; color: #243c58; background: white; }
button { min-height: 44px; padding: 9px 17px; border: 1px solid #7396c2; border-radius: 8px; font: inherit; background: #e3edf9; color: #214c83; cursor: pointer; touch-action: manipulation; }
button[type='submit'] { background: #2465b2; color: white; }button:disabled { cursor: default; opacity: .55; }button:focus, input:focus, select:focus { outline: 3px solid #98b9e7; outline-offset: 2px; }
.workflow-info, .workflow-hint { margin-top: 8px; color: #52657d; line-height: 1.7; }.workflow-info { margin: 0; padding: 12px 18px; background: #eaf0f9; border-radius: 10px; }
.workflow-error { margin-top: 12px; padding: 12px 15px; color: #a52c32; background: #fff0f0; border: 1px solid #e3b2b4; border-radius: 8px; overflow-wrap: break-word; }
.workflow-notice { margin-top: 12px; padding: 12px 15px; background: #e7f3ed; border-radius: 8px; color: #285f4c; }
.workflow-table-scroll { overflow-x: auto; margin-top: 12px; }table { width: 100%; border-collapse: collapse; text-align: left; }th, td { padding: 12px 10px; border-bottom: 1px solid #d2dce9; overflow-wrap: anywhere; }th { color: #425a77; white-space: nowrap; }
.workflow-selected { background: #e2edf9; }.workflow-task-actions { margin-top: 16px; display: flex; flex-wrap: wrap; align-items: center; gap: 14px; overflow-wrap: anywhere; }
.workflow-row-actions button { margin: 2px 8px 2px 0; }
.cancel-deposit-button { color: #a52c32; border-color: #d9a4a7; background: #fff0f0; }
.workflow-pagination { display: flex; justify-content: flex-end; align-items: center; gap: 14px; margin-top: 12px; }
.workflow-stations { display: grid; grid-template-columns: repeat(auto-fit, minmax(150px, 1fr)); gap: 12px; margin-top: 16px; }.workflow-stations button { min-height: 116px; display: grid; align-content: center; gap: 5px; }
.workflow-station-layer { margin-top: 18px; padding: 16px; border: 1px solid #c6d4e6; border-radius: 12px; background: #eef3fa; }
.workflow-station-layer h3 { font-size: 17px; }
.reserved-door-details { display: grid; grid-template-columns: max-content 1fr; gap: 6px 14px; margin-top: 10px; }
.reserved-door-details dd { margin: 0; overflow-wrap: anywhere; }
.reserved-door-confirm { margin-left: 8px; background: #2465b2; color: #fff; }
@media (max-width: 650px) { .workflow-header { padding: 12px 16px; }.workflow-content { padding: 12px; }.workflow-panel { padding: 16px; }.workflow-form button { width: 100%; } }
.barcode-field { display: grid; gap: 7px; flex: 1 1 260px; min-width: 0; }
.barcode-input { position: relative; min-width: 0; }
.barcode-input.has-clear-button input { padding-inline-end: 46px; }
.barcode-input .clear-barcode-button {
  position: absolute;
  inset-block: 1px;
  inset-inline-end: 1px;
  width: 44px;
  min-height: 0;
  padding: 0;
  border: 0;
  background: transparent;
}
</style>
