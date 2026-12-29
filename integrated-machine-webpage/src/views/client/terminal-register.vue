<template>
  <div class="sample-login-page" @click="closeRegistrationKeyboard" @keydown.esc="closeRegistrationKeyboard">
    <header class="sample-login-header">
      <button type="button" class="sample-login-back" :disabled="busy" @click="back"><Icon type="ios-arrow-back" /> 退出注册</button>
      <span>人员注册 · 管理员操作</span>
    </header>
    <main class="sample-login-main">
      <section class="sample-login-card registration-card">
        <div class="registration-card-header">
          <span class="sample-login-badge">人员与特征管理</span>
          <button v-if="authorized" type="button" class="sample-login-back"
                  :disabled="fullscreenExiting" @click="requestFullscreenExit">
            <Icon type="md-contract" aria-hidden="true" /> 退出全屏
          </button>
        </div>
        <p v-if="fullscreenNotice" class="sample-login-tip registration-fullscreen-notice" role="status">{{ fullscreenNotice }}</p>
        <h1>人员注册</h1>
        <p class="sample-login-description">选择已有人员或新增账号，再录入人脸、指静脉</p>
        <p v-if="!authorized && !errorMessage" role="status">正在验证管理员权限…</p>
        <template v-if="authorized">
          <div class="registration-tabs" role="tablist" aria-label="人员来源">
            <button type="button" role="tab" :aria-selected="mode === 'existing'" :class="{ active: mode === 'existing' }" :disabled="busy" @click="showExisting">已有 WMS 人员</button>
            <button type="button" role="tab" :aria-selected="mode === 'new'" :class="{ active: mode === 'new' }" :disabled="busy" @click="showCreate">新增人员</button>
          </div>
          <div class="sample-login-panel">
            <form v-if="mode === 'new'" @submit.prevent="createUser">
              <div v-for="field in registrationFields" :key="field.key">
                <label :for="field.id">{{ field.label }}</label>
                <input :id="field.id" v-model="newUser[field.key]" :type="field.type" :maxlength="field.maxLength"
                  :autocomplete="field.autocomplete" required :disabled="busy"
                  @click.stop="openRegistrationKeyboard(field.key, $event)">
                <TerminalKeyboard v-if="registrationKeyboardField === field.key" :disabled="busy"
                  @click.native.stop @type-key="typeRegistrationKey" />
              </div>
              <fieldset class="registration-roles" :disabled="busy"><legend>分配角色（至少一个）</legend>
                <label v-for="role in roles" :key="role.id"><input v-model="newUser.roleNames" type="checkbox" :value="role.name"> {{ roleLabel(role.name) }}</label>
                <p v-if="!roles.length">没有可选角色，请检查角色配置和管理员权限。</p>
              </fieldset>
              <button type="submit" class="sample-login-submit" :disabled="busy || !roles.length">{{ busy ? '正在处理…' : '创建账号并继续录入' }}</button>
            </form>
            <template v-else>
              <label for="registration-person">选择 WMS 人员</label>
              <AutoComplete v-model="personQuery" element-id="registration-person" class="registration-person-picker"
                placeholder="输入账号或姓名查询，或展开选择人员" icon="ios-arrow-down" size="large" clearable :disabled="busy"
                @on-change="queueUserSearch" @on-select="choosePerson">
                <Option v-if="usersLoading" value="__registration_loading__" :label="personQuery" disabled>正在查询人员…</Option>
                <Option v-else-if="!users.length" value="__registration_empty__" :label="personQuery" disabled>未找到匹配人员，请修改账号或姓名</Option>
                <Option v-for="user in usersLoading ? [] : users" :key="user.id" :value="personLabel(user)" :disabled="user.isActive === false">
                  {{ personLabel(user) }}{{ user.isActive === false ? '（已停用）' : '' }}
                </Option>
              </AutoComplete>
              <p class="registration-person-hint" role="status">{{ usersLoading ? '正在查询人员，请稍候…' : '支持输入账号或姓名查询；请从下拉结果中选择需要录入的人员。' }}</p>
              <div class="registration-pagination">
                <button type="button" :disabled="busy || usersLoading || pageIndex <= 1" @click="search(pageIndex - 1)">上一页</button>
                <span>第 {{ pageIndex }} 页 · 共 {{ totalCount }} 人</span>
                <button type="button" :disabled="busy || usersLoading || pageIndex * 20 >= totalCount" @click="search(pageIndex + 1)">下一页</button>
              </div>
              <template v-if="selectedUser">
                <div class="registration-selected-actions">
                  <p class="registration-selected">正在为 <strong>{{ selectedUser.name || selectedUser.userName }}</strong>（{{ selectedUser.userName }}）录入</p>
                  <div class="registration-account-actions">
                    <button type="button" class="sample-login-back" :disabled="busy" @click="showPasswordReset">忘记密码</button>
                    <button type="button" class="sample-login-back registration-delete-user" :disabled="busy" @click="showDeleteUser">删除用户</button>
                  </div>
                </div>
                <div class="registration-bindings">
                  <strong>当前特征绑定</strong>
                  <p v-if="!bindings.length">尚未绑定特征</p>
                  <template v-for="binding in bindings">
                    <div v-if="binding.faceId" :key="binding.id + '-face'" class="registration-binding-row">
                      <span>人脸 {{ binding.faceId }} · {{ binding.isEnabled ? '已启用' : '未启用' }}</span>
                      <button type="button" :disabled="busy" @click="showDeleteFeature(binding, 'face')">删除人脸</button>
                    </div>
                    <div v-if="binding.fingerId" :key="binding.id + '-vein'" class="registration-binding-row">
                      <span>指静脉 {{ binding.fingerId }} · {{ binding.isEnabled ? '已启用' : '未启用' }}</span>
                      <button type="button" :disabled="busy" @click="showDeleteFeature(binding, 'vein')">删除指静脉</button>
                    </div>
                  </template>
                  <button type="button" :disabled="busy" @click="refreshBindings">刷新绑定</button>
                </div>
                <div class="registration-tabs" role="tablist" aria-label="录入方式">
                  <button type="button" role="tab" :aria-selected="method === 'face'" :class="{ active: method === 'face' }" :disabled="busy" @click="changeMethod('face')">录入人脸</button>
                  <button type="button" role="tab" :aria-selected="method === 'vein'" :class="{ active: method === 'vein' }" :disabled="busy" @click="changeMethod('vein')">录入指静脉</button>
                </div>
                <terminal-camera-preview v-if="method === 'face'" ref="camera" :disabled="busy" />
                <div v-else class="sample-login-device">
                  <div class="sample-login-finger"><img src="../../images/finger.png" alt="指静脉采集示意"></div>
                  <p>全程使用同一根手指，每次放回时保持相同位置和方向；采集成功后完全移开，等待下一次提示。</p>
                  <div v-if="veinProgress" class="registration-vein-progress" :class="'is-' + veinProgress.stage" role="status" aria-live="polite">
                    <p class="registration-vein-prompt">{{ veinProgress.message }}</p>
                    <p class="registration-vein-count">已采集 {{ veinProgress.completedSamples }} / 6 次</p>
                    <ol class="registration-vein-steps" aria-label="六次采集进度">
                      <li v-for="step in 6" :key="step" :class="{ completed: step <= veinProgress.completedSamples }" :aria-label="'第' + step + '次' + (step <= veinProgress.completedSamples ? '已采集' : '待采集')">{{ step <= veinProgress.completedSamples ? '✓' : step }}</li>
                    </ol>
                  </div>
                  <p v-else>点击开始后，请根据本页面的实时提示操作，共采集六次。</p>
                  <p v-if="progressWarning" class="registration-progress-warning" role="status">{{ progressWarning }}</p>
                </div>
                <button type="button" class="sample-login-submit" :disabled="busy" @click="enroll">{{ busy ? '正在处理，请稍候…' : (method === 'face' ? '拍照录入人脸并绑定账号' : '开始六次指静脉录入并绑定账号') }}</button>
              </template>
            </template>
          </div>
        </template>
        <p v-if="errorMessage" class="sample-login-error" role="alert">{{ errorMessage }}</p>
        <p v-if="successMessage" class="registration-success" role="status">{{ successMessage }}</p>
        <p class="sample-login-tip">录入成功后自动绑定所选账号。操作期间请等待结果，退出注册后将清除管理员会话。</p>
      </section>
    </main>
    <Modal :value="confirmFullscreenExit" title="退出全屏" :mask-closable="false" :closable="false"
      class="registration-touch-modal" :width="760" :transfer="false" @on-cancel="confirmFullscreenExit = false">
      <p>确定退出全屏？当前注册页面和已填写的内容会保留。</p>
      <template slot="footer">
        <Button @click="confirmFullscreenExit = false">取消</Button>
        <button v-if="confirmFullscreenExit && authorized" type="button" class="ivu-btn ivu-btn-primary"
          data-terminal-exit-fullscreen @click="exitFullscreen">确认退出</button>
      </template>
    </Modal>
    <Modal :value="!!featureDeleteTarget" title="确认删除特征" :mask-closable="false" :closable="false"
      :transfer="false" @on-cancel="cancelDeleteFeature">
      <p v-if="featureDeleteTarget">
        确认删除账号 <strong>{{ featureDeleteTarget.userName }}</strong> 的{{ featureDeleteTarget.name }}
        {{ featureDeleteTarget.number }}？删除后需要重新录入才能使用该特征登录。
      </p>
      <template slot="footer">
        <button type="button" :disabled="busy" @click="cancelDeleteFeature">取消</button>
        <button type="button" class="registration-delete-user" :disabled="busy" @click="confirmDeleteFeature">确认删除</button>
      </template>
    </Modal>
    <Modal :value="!!deleteTarget" title="确认删除用户" :mask-closable="false" :closable="false"
      :transfer="false" @on-cancel="cancelDeleteUser">
      <form v-if="deleteTarget" class="registration-delete-confirm" @submit.prevent="confirmDeleteUser">
        <p>确认删除账号 <strong>{{ deleteTarget.userName }}</strong>？删除后该账号将无法重新登录。</p>
        <label for="delete-user-password">当前管理员登录密码</label>
        <input id="delete-user-password" v-model="deletePassword" type="password" autocomplete="current-password"
          required :disabled="busy" />
        <p v-if="deleteError" class="sample-login-error" role="alert">{{ deleteError }}</p>
      </form>
      <template slot="footer">
        <button type="button" class="sample-login-back" :disabled="busy" @click="cancelDeleteUser">取消</button>
        <button type="button" class="registration-delete-user" :disabled="busy || !deletePassword"
          @click="confirmDeleteUser">{{ busy ? '正在删除…' : '确认删除' }}</button>
      </template>
    </Modal>
    <Modal :value="!!resetTarget" title="忘记密码" :mask-closable="false" :closable="false"
      class="registration-touch-modal registration-password-reset" :width="760" :transfer="false" @on-cancel="cancelPasswordReset">
      <form v-if="resetTarget" class="registration-delete-confirm" @submit.prevent="confirmPasswordReset">
        <p>为账号 <strong>{{ resetTarget.userName }}</strong> 重设登录密码。</p>
        <div v-for="field in resetPasswordFields" :key="field.key">
          <label :for="field.id">{{ field.label }}</label>
          <input :id="field.id" v-model="resetForm[field.key]" type="password" :autocomplete="field.autocomplete"
            :disabled="busy" required @click.stop="openRegistrationKeyboard(field.key, $event)">
          <TerminalKeyboard v-if="registrationKeyboardField === field.key" :disabled="busy"
            @click.native.stop @type-key="typeRegistrationKey" />
        </div>
        <p v-if="resetError" class="sample-login-error" role="alert">{{ resetError }}</p>
      </form>
      <template slot="footer">
        <Button :disabled="busy" @click="cancelPasswordReset">取消</Button>
        <Button type="primary" :loading="busy" :disabled="!resetForm.administratorPassword || !resetForm.newPassword || !resetForm.confirmNewPassword"
          @click="confirmPasswordReset">确认重设</Button>
      </template>
    </Modal>
  </div>
</template>
<script lang="ts">
import { Component } from 'vue-property-decorator';
import axios, { CancelTokenSource } from 'axios';
import Cookies from 'js-cookie';
import AbpBase from '../../lib/abpbase';
import Util from '../../lib/util';
import AppConsts from '../../lib/appconst';
import TerminalCameraPreview from './terminal-camera-preview.vue';
import TerminalKeyboard from './terminal-keyboard.vue';
import { typeTerminalKey } from '../../lib/terminal-keyboard';
import { waitForEdgeFullscreenExit } from '../../lib/terminal-edge-fullscreen';
import { RegistrationUser, RegistrationBinding, RegistrationProgress, isTerminalAdmin, checkRegistrationAccess, searchRegistrationUsers, registrationRoles,
  createRegistrationUser, deleteRegistrationUser, resetRegistrationPassword, registrationBindings, deleteRegistrationFeature, enrollRegistrationUser, registrationError, registrationUserError,
  createRegistrationOperationId, registrationProgress } from '../../lib/terminal-registration';

/** 新增人员表单中使用屏幕键盘的编辑字段。 */
type RegistrationField = 'userName' | 'name' | 'password' | 'confirmPassword';
/** 密码重设弹窗中使用屏幕键盘的字段。 */
type ResetPasswordField = 'administratorPassword' | 'newPassword' | 'confirmNewPassword';

/** 管理员专用人员注册页，复用 WMS 账号和绑定，所有设备操作均经 WMS 授权后执行。 */
@Component({ components: { TerminalCameraPreview, TerminalKeyboard } })
export default class TerminalRegister extends AbpBase {
  /** 服务端已确认管理员权限后才显示人员及设备操作。 */
  authorized: boolean = false;
  /** 查询、创建或采集中禁用重复操作，避免覆盖人员选择或并发占用设备。 */
  busy: boolean = false;
  /** 已有人员选择或新账号创建模式。 */
  mode: string = 'existing';
  /** 当前查询关键词。 */
  filter: string = '';
  /** 合并选择框中的查询文本或已选人员显示名称，实际录入目标始终由 GUID 指定。 */
  personQuery: string = '';
  /** 人员列表查询单独加载，不锁定输入，支持继续输入及取消过时查询。 */
  usersLoading: boolean = false;
  /** 当前人员列表页，从 1 开始。 */
  pageIndex: number = 1;
  /** 查询匹配的人员总数。 */
  totalCount: number = 0;
  /** 当前页已有账号。 */
  users: RegistrationUser[] = [];
  /** 当前选定账号的稳定 GUID。 */
  selectedUserId: string = '';
  /** 二次确认时锁定要删除的原账号和当前管理员输入的密码。 */
  deleteTarget: RegistrationUser | null = null;
  deletePassword = '';
  deleteError = '';
  /** 锁定待重设密码的账号，并临时保存弹窗输入。 */
  resetTarget: RegistrationUser | null = null;
  resetForm = { administratorPassword: '', newPassword: '', confirmNewPassword: '' };
  resetError = '';
  /** 密码重设需要管理员凭证及两次新密码输入。 */
  readonly resetPasswordFields = [
    { key: 'administratorPassword', id: 'reset-administrator-password', label: '当前管理员密码', autocomplete: 'current-password' },
    { key: 'newPassword', id: 'reset-new-password', label: '新密码', autocomplete: 'new-password' },
    { key: 'confirmNewPassword', id: 'reset-confirm-password', label: '确认新密码', autocomplete: 'new-password' }
  ] as const;
  /** 页面内删除确认锁定人员和特征编号，避免浏览器原生弹窗打断全屏。 */
  featureDeleteTarget: {
    userId: string; userName: string; bindingId: string; method: 'face' | 'vein'; name: string; number: number;
  } | null = null;
  /** 当前人员的绑定与未启用预留记录。 */
  bindings: RegistrationBinding[] = [];
  /** 新人员可分配的现有角色。 */
  roles: any[] = [];
  /** 新账号资料只保存在当前页面，创建成功或离开时清除密码。 */
  newUser = { userName: '', name: '', password: '', confirmPassword: '', roleNames: [] as string[] };
  /** 可输入字段的标签、输入类型与长度约束。 */
  readonly registrationFields = [
    { key: 'userName', id: 'new-person-account', label: '登录账号', type: 'text', maxLength: 256, autocomplete: 'off' },
    { key: 'name', id: 'new-person-name', label: '姓名', type: 'text', maxLength: 64, autocomplete: 'off' },
    { key: 'password', id: 'new-person-password', label: '初始密码', type: 'password', autocomplete: 'new-password' },
    { key: 'confirmPassword', id: 'new-person-confirm', label: '确认初始密码', type: 'password', autocomplete: 'new-password' }
  ] as const;
  /** 当前屏幕键盘绑定的新增人员字段，空字符串表示关闭。 */
  registrationKeyboardField: RegistrationField | ResetPasswordField | '' = '';
  /** 当前录入方式：face 或 vein。 */
  method: string = 'face';
  /** 最近一次操作失败原因。 */
  errorMessage: string = '';
  /** 最近一次创建或录入的确认结果。 */
  successMessage: string = '';
  /** 窗口无法通过网页全屏接口退出时显示浏览器操作提示。 */
  fullscreenNotice: string = '';
  /** 页面内退出确认的显示状态，点击取消时保持全屏。 */
  confirmFullscreenExit = false;
  /** 等待全屏退出结果期间阻止重复点击。 */
  fullscreenExiting = false;
  /** 设备返回的本次指静脉进度，只在原录入请求成功后展示绑定完成。 */
  veinProgress: RegistrationProgress | null = null;
  /** 进度查询故障单独提示，不中断仍在执行的设备录入。 */
  progressWarning: string = '';
  /** 顺序轮询的下一次定时器，避免慢请求造成重叠查询。 */
  private progressTimer: ReturnType<typeof setTimeout> | null = null;
  /** 当前进度查询可单独取消，不能因此取消原录入请求。 */
  private progressRequest: CancelTokenSource | null = null;
  /** 只接收当前操作的提示，隔离迟到响应。 */
  private operationId: string = '';
  /** 页面离开时取消仍在等待的 HTTP 响应，不将迟到结果写回界面。 */
  private request: CancelTokenSource = axios.CancelToken.source();
  /** 组件是否已经离开，避免异步响应触发新操作。 */
  private disposed: boolean = false;
  /** 输入查询的短延迟定时器，减少连续按键带来的后台请求。 */
  private userSearchTimer: ReturnType<typeof setTimeout> | null = null;
  /** 当前人员查询请求，输入新关键词、切换页面或离开时取消。 */
  private userSearchRequest: CancelTokenSource | null = null;
  /** 查询代次，禁止旧关键词或旧分页的迟到结果覆盖当前列表。 */
  private userSearchGeneration: number = 0;

  /** 当前选定的人员，搜索翻页后必须重新选择，避免将特征录给隐藏的旧选择。 */
  get selectedUser(): RegistrationUser | undefined { return this.users.find(user => user.id === this.selectedUserId); }

  /** 先检查服务端权限，通过后才查询人员。 */
  async created() {
    if (!isTerminalAdmin(this.$store.state.session.user)) { this.requireLogin(); return; }
    try {
      await checkRegistrationAccess(this.request.token);
      if (this.disposed) return;
      this.authorized = true;
      await this.search(1);
    } catch (error) {
      if (!this.disposed && !axios.isCancel(error)) {
        this.errorMessage = registrationError(error);
        this.authorized = false;
      }
    }
  }

  /** 下拉选项显示账号和姓名，避免仅凭同名人员选择录入对象。 */
  personLabel(user: RegistrationUser): string { return user.userName + (user.name ? ' · ' + user.name : ''); }

  /** 输入即清除旧录入目标，停顿 250 毫秒后按账号或姓名查询，清空时恢复全部人员。 */
  queueUserSearch(query: string) {
    if (!this.authorized || this.busy || this.mode !== 'existing') return;
    query = typeof query === 'string' ? query : '';
    if (this.selectedUser && query === this.personLabel(this.selectedUser)) return;
    this.cancelUserSearch();
    this.filter = query.trim();
    this.selectedUserId = '';
    this.bindings = [];
    this.successMessage = '';
    this.clearProgress();
    this.usersLoading = true;
    this.userSearchTimer = setTimeout(() => {
      this.userSearchTimer = null;
      this.search(1);
    }, 250);
  }

  /** 只有明确选择下拉候选才设置账号 GUID，手工输入的文本不能直接成为录入目标。 */
  async choosePerson(label: string) {
    if (!this.authorized || this.busy || this.usersLoading) return;
    const user = this.users.find(item => this.personLabel(item) === label && item.isActive !== false);
    if (!user) return;
    this.cancelUserSearch();
    this.selectedUserId = user.id;
    this.personQuery = this.personLabel(user);
    await this.selectUser();
  }

  /** 从新增模式返回已有人员时重新打开完整列表，不继承上一次输入的筛选条件。 */
  async showExisting() {
    if (this.busy || this.mode === 'existing') return;
    this.closeRegistrationKeyboard();
    this.mode = 'existing';
    this.personQuery = '';
    this.filter = '';
    await this.search(1);
  }

  /** 查询指定页人员，独立管理加载状态，并以请求代次阻止旧结果覆盖新关键词。 */
  async search(page: number) {
    if (!this.authorized || this.busy) return;
    this.cancelUserSearch();
    const generation = this.userSearchGeneration;
    const request = axios.CancelToken.source();
    this.userSearchRequest = request;
    this.clearProgress();
    this.usersLoading = true;
    this.errorMessage = '';
    this.personQuery = this.filter;
    this.selectedUserId = '';
    this.bindings = [];
    this.users = [];
    this.totalCount = 0;
    this.pageIndex = page;
    this.successMessage = '';
    try {
      const result = await searchRegistrationUsers(this.filter.trim(), page, request.token);
      if (this.disposed || generation !== this.userSearchGeneration) return;
      this.users = result.items || [];
      this.totalCount = result.totalCount;
      this.pageIndex = page;
    } catch (error) {
      if (generation === this.userSearchGeneration) this.reportError(error);
    } finally {
      if (generation === this.userSearchGeneration) { this.usersLoading = false; this.userSearchRequest = null; }
    }
  }

  /** 取消人员查询及延迟操作，离开模式后不再接受旧列表响应。 */
  private cancelUserSearch() {
    this.userSearchGeneration++;
    if (this.userSearchTimer !== null) clearTimeout(this.userSearchTimer);
    this.userSearchTimer = null;
    if (this.userSearchRequest) this.userSearchRequest.cancel('registration user query replaced');
    this.userSearchRequest = null;
    this.usersLoading = false;
  }

  /** 选人后清空旧提示并重新查询绑定。 */
  async selectUser() {
    this.cancelUserSearch();
    this.clearProgress();
    this.successMessage = '';
    this.bindings = [];
    await this.refreshBindings();
  }

  /** 查询所选账号的绑定，失败时保留明确错误，不影响已经完成的设备结果。 */
  async refreshBindings() {
    if (!this.authorized || this.busy || !this.selectedUserId) return;
    this.busy = true;
    this.errorMessage = '';
    try {
      const bindings = await registrationBindings(this.selectedUserId, this.request.token);
      if (!this.disposed) this.bindings = bindings;
    } catch (error) { this.reportError(error); }
    finally { this.busy = false; }
  }

  /** 显示待删除账号，等待管理员输入当前登录密码。 */
  showDeleteUser() {
    if (!this.authorized || this.busy || !this.selectedUser) return;
    this.deleteTarget = this.selectedUser;
    this.deletePassword = '';
    this.deleteError = '';
  }

  /** 关闭确认并清除临时密码。 */
  cancelDeleteUser() {
    if (this.busy) return;
    this.deleteTarget = null;
    this.deletePassword = '';
    this.deleteError = '';
  }

  /** 仅在确认后提交，并在删除成功后重新查询人员列表。 */
  async confirmDeleteUser() {
    const target = this.deleteTarget;
    if (!this.authorized || this.busy || !target || !this.deletePassword) return;
    const password = this.deletePassword;
    this.deletePassword = '';
    this.deleteError = '';
    this.busy = true;
    try {
      await deleteRegistrationUser(target.id, password, this.request.token);
      if (this.disposed) return;
      this.deleteTarget = null;
      this.selectedUserId = '';
      this.personQuery = '';
      this.filter = '';
      this.bindings = [];
      this.users = this.users.filter(user => user.id !== target.id);
    } catch (error) {
      if (this.disposed || axios.isCancel(error)) return;
      if (error.response && (error.response.status === 401 || error.response.status === 403)) {
        this.deleteTarget = null;
        this.reportError(error);
      } else this.deleteError = registrationError(error);
      return;
    } finally {
      this.busy = false;
    }
    await this.search(1);
    if (!this.disposed) this.successMessage = `账号 ${target.userName} 已删除。`;
  }

  /** 显示当前选中账号，避免重设请求被后续人员选择改变。 */
  showPasswordReset() {
    if (!this.authorized || this.busy || !this.selectedUser) return;
    this.clearPasswordResetForm();
    this.resetTarget = this.selectedUser;
    this.errorMessage = '';
    this.successMessage = '';
  }

  /** 取消重设，清除为本次操作输入的密码。 */
  cancelPasswordReset() {
    if (this.busy) return;
    this.resetTarget = null;
    this.clearPasswordResetForm();
  }

  /** 清除重设弹窗中的密码、输入焦点和提示。 */
  private clearPasswordResetForm() {
    this.resetForm = { administratorPassword: '', newPassword: '', confirmNewPassword: '' };
    this.resetError = '';
    this.closeRegistrationKeyboard();
  }

  /** 校验两次新密码后，请求 WMS 验证管理员密码并重设选定账号。 */
  async confirmPasswordReset() {
    const target = this.resetTarget;
    const { administratorPassword, newPassword, confirmNewPassword } = this.resetForm;
    if (!this.authorized || this.busy || !target || !administratorPassword || !newPassword || !confirmNewPassword) return;
    if (newPassword !== confirmNewPassword) {
      this.resetError = '两次输入的新密码不一致。';
      return;
    }
    this.clearPasswordResetForm();
    this.busy = true;
    try {
      await resetRegistrationPassword(target.id, administratorPassword, newPassword, this.request.token);
      if (this.disposed) return;
      this.resetTarget = null;
      this.successMessage = `账号 ${target.userName} 的密码已重设，请使用新密码登录。`;
    } catch (error) {
      if (this.disposed || axios.isCancel(error)) return;
      if (error.response && (error.response.status === 401 || error.response.status === 403)) {
        this.resetTarget = null;
        this.reportError(error);
      } else {
        this.resetError = error.code === 'ECONNABORTED'
          ? '密码重设结果未确认，请核对后再重试。'
          : registrationUserError(error, '密码重设失败，请检查填写内容后重试。');
      }
    } finally {
      this.busy = false;
    }
  }

  /** 在当前全屏页面内显示待删除的人脸或指静脉。 */
  showDeleteFeature(binding: RegistrationBinding, method: 'face' | 'vein') {
    const user = this.selectedUser;
    if (!this.authorized || this.busy || !user) return;
    const name = method === 'face' ? '人脸' : '指静脉';
    const number = method === 'face' ? binding.faceId : binding.fingerId;
    if (number) this.featureDeleteTarget = { userId: user.id, userName: user.userName, bindingId: binding.id, method, name, number };
  }

  /** 关闭确认弹窗。 */
  cancelDeleteFeature() { this.featureDeleteTarget = null; }

  /** 二次确认后删除指定特征，设备失败时保留原列表。 */
  async confirmDeleteFeature() {
    const target = this.featureDeleteTarget;
    if (!target || !this.authorized || this.busy || target.userId !== this.selectedUserId) return;
    const { userId, bindingId, method, name, number } = target;
    this.featureDeleteTarget = null;
    this.busy = true;
    this.errorMessage = '';
    this.successMessage = '';
    try {
      await deleteRegistrationFeature(userId, bindingId, method, this.request.token);
      if (this.disposed) return;
      this.bindings = this.bindings.map(item => item.id !== bindingId ? item : {
        ...item, faceId: method === 'face' ? null : item.faceId, fingerId: method === 'vein' ? null : item.fingerId
      }).filter(item => item.faceId || item.fingerId);
      this.successMessage = `${name} ${number} 已删除。`;
    } catch (error) { this.reportError(error); }
    finally { this.busy = false; }
  }

  /** 显示一体机内置角色的中文名称，自定义角色沿用 WMS 返回的名称。 */
  roleLabel(name: string): string {
    if (name === 'admin') return '管理员';
    if (name === 'user') return '普通用户';
    return name;
  }

  /** 新增账号前加载可分配角色，不假定某个业务角色必然存在。 */
  async showCreate() {
    if (this.busy) return;
    this.cancelUserSearch();
    this.clearProgress();
    this.mode = 'new';
    this.errorMessage = '';
    this.successMessage = '';
    this.busy = true;
    try {
      const roles = await registrationRoles(this.request.token);
      if (!this.disposed) this.roles = roles;
    } catch (error) { this.reportError(error); }
    finally { this.busy = false; }
  }

  /** 将屏幕键盘展开在点击的输入框下方，并确保该区域可见。 */
  openRegistrationKeyboard(field: RegistrationField | ResetPasswordField, event: MouseEvent) {
    if (!this.authorized || this.busy || (!this.resetTarget && this.mode !== 'new') || this.registrationKeyboardField === field) return;
    const input = event.currentTarget as HTMLInputElement;
    this.registrationKeyboardField = field;
    this.$nextTick(() => {
      if (this.registrationKeyboardField === field && input.parentElement) {
        input.parentElement.scrollIntoView({ block: 'nearest' });
      }
    });
  }

  /** 点击表单其他区域、取消输入或提交时收起键盘。 */
  closeRegistrationKeyboard() {
    this.registrationKeyboardField = '';
  }

  /** 仅修改当前字段，沿用原输入框的光标、选区和最大长度。 */
  typeRegistrationKey(key?: string) {
    if (!this.authorized || this.busy || (!this.resetTarget && this.mode !== 'new')) return;
    const fields: ReadonlyArray<{ key: RegistrationField | ResetPasswordField; id: string }> =
      this.resetTarget ? this.resetPasswordFields : this.registrationFields;
    const field = fields.find(item => item.key === this.registrationKeyboardField);
    if (!field) return;
    const input = this.$el.querySelector<HTMLInputElement>('#' + field.id);
    if (!input) return;
    const selected = (input.selectionEnd || 0) - (input.selectionStart || 0);
    if (key && input.maxLength >= 0 && input.value.length - selected + key.length > input.maxLength) return;
    typeTerminalKey(input, key);
  }

  /** 创建成功后直接选中新账号进入录入；设备录入失败不会重复创建账号。 */
  async createUser() {
    if (!this.authorized || this.busy) return;
    this.closeRegistrationKeyboard();
    this.errorMessage = '';
    if (!this.newUser.userName.trim() || !this.newUser.name.trim() || !this.newUser.password) {
      this.errorMessage = '请完整填写账号、姓名和初始密码。'; return;
    }
    if (this.newUser.password !== this.newUser.confirmPassword) { this.errorMessage = '两次输入的初始密码不一致。'; return; }
    if (!this.newUser.roleNames.length) { this.errorMessage = '请至少分配一个角色。'; return; }
    this.busy = true;
    this.successMessage = '';
    try {
      const user = await createRegistrationUser({
        userName: this.newUser.userName.trim(), name: this.newUser.name.trim(),
        password: this.newUser.password, roleNames: this.newUser.roleNames, isActive: true
      }, this.request.token);
      if (this.disposed) return;
      this.users = [user];
      this.selectedUserId = user.id;
      this.personQuery = this.personLabel(user);
      this.filter = '';
      this.bindings = [];
      this.mode = 'existing';
      this.pageIndex = 1;
      this.totalCount = 1;
      this.newUser = { userName: '', name: '', password: '', confirmPassword: '', roleNames: [] };
      this.successMessage = 'WMS 账号创建成功，请继续录入人脸或指静脉。';
    } catch (error) { this.reportError(error, registrationUserError); }
    finally { this.busy = false; }
  }

  /** 切换录入方式时清空上一次操作提示。 */
  changeMethod(method: string) {
    if (this.busy || this.method === method) return;
    this.clearProgress();
    this.method = method;
    this.errorMessage = '';
    this.successMessage = '';
  }

  /** 以当前所选账号为唯一录入目标，成功响应后更新绑定，失败或超时不自动重试。 */
  async enroll() {
    if (!this.authorized || this.busy || !this.selectedUser) return;
    this.clearProgress();
    this.errorMessage = '';
    this.successMessage = '';
    try {
      const image = this.method === 'face' ? (this.$refs.camera as TerminalCameraPreview).capture() : '';
      const operationId = this.method === 'vein' ? createRegistrationOperationId() : undefined;
      this.busy = true;
      const enrollment = enrollRegistrationUser(this.selectedUserId, this.method, undefined, image, this.request.token, operationId);
      if (operationId) this.startProgress(this.selectedUserId, operationId);
      const binding = await enrollment;
      if (this.disposed) return;
      this.bindings = this.bindings.filter(item => item.id !== binding.id).concat([binding]);
      this.successMessage = (this.method === 'face' ? '人脸' : '指静脉') + '录入成功，已绑定当前账号，可用于登录。';
      if (this.veinProgress) this.veinProgress = { ...this.veinProgress, stage: 'completed', message: this.successMessage,
        completedSamples: 6, isComplete: true, success: true };
      this.progressWarning = '';
    } catch (error) {
      this.reportError(error);
      if (!this.disposed && this.veinProgress) this.veinProgress = { ...this.veinProgress, stage: 'failed',
        message: '本次录入未完成，请查看下方原因。', isComplete: true, success: false };
    }
    finally { this.stopProgress(); this.busy = false; }
  }

  /** 原录入请求发出后开始查询，不通过计时推测采集成功。 */
  private startProgress(userId: string, operationId: string) {
    this.operationId = operationId;
    this.veinProgress = { operationId, stage: 'preparing', message: '正在连接设备，请准备使用同一根手指完成六次录入。',
      completedSamples: 0, totalSamples: 6, isComplete: false };
    this.progressTimer = setTimeout(() => this.pollProgress(userId, operationId), 0);
  }

  /** 顺序读取设备当前指令；查询故障保留原录入请求，恢复连接后继续接收提示。 */
  private async pollProgress(userId: string, operationId: string) {
    if (this.disposed || this.operationId !== operationId || !this.busy) return;
    this.progressTimer = null;
    const request = axios.CancelToken.source();
    this.progressRequest = request;
    try {
      const progress = await registrationProgress(userId, operationId, request.token);
      if (this.disposed || this.operationId !== operationId) return;
      this.veinProgress = progress;
      this.progressWarning = '';
    } catch (error) {
      if (!this.disposed && this.operationId === operationId && !axios.isCancel(error)) {
        this.progressWarning = registrationError(error);
        if (this.veinProgress && !this.veinProgress.isComplete) this.veinProgress = { ...this.veinProgress,
          stage: 'unavailable', message: '实时提示暂不可用，请查看设备终端提示，等待本次录入结果。' };
      }
    } finally {
      if (this.progressRequest === request) this.progressRequest = null;
      if (!this.disposed && this.operationId === operationId && this.busy && this.veinProgress && !this.veinProgress.isComplete)
        this.progressTimer = setTimeout(() => this.pollProgress(userId, operationId), 400);
    }
  }

  /** 原请求结束或离开页面时停止查询，迟到响应由操作标识检查丢弃。 */
  private stopProgress() {
    this.operationId = '';
    if (this.progressTimer !== null) clearTimeout(this.progressTimer);
    this.progressTimer = null;
    if (this.progressRequest) this.progressRequest.cancel('registration progress stopped');
    this.progressRequest = null;
  }

  /** 更换人员、方式或开始新操作时清除上一次进度，避免提示指向旧目标。 */
  private clearProgress() {
    this.stopProgress();
    this.veinProgress = null;
    this.progressWarning = '';
  }

  /** 只处理仍属于本页面的失败，可按操作转换提示；权限失效时立即隐藏操作区域。 */
  private reportError(error: any, formatError: (error: any) => string = registrationError) {
    if (this.disposed || axios.isCancel(error)) return;
    this.errorMessage = formatError(error);
    if (error.response && (error.response.status === 401 || error.response.status === 403)) this.authorized = false;
  }

  /** 当前会话不是管理员时转到本轮账号密码验证。 */
  private requireLogin() { this.$router.replace({ name: 'terminal-login', query: { next: 'userregister' } }); }

  /** 主动退出人员注册，清理工作由组件销毁钩子统一执行。 */
  back() { if (!this.busy) this.$router.replace({ name: 'client' }); }

  /** 打开页面内确认弹窗，首次点击不改变浏览器全屏状态。 */
  requestFullscreenExit() {
    if (!this.authorized || this.fullscreenExiting) return;
    this.fullscreenNotice = '';
    this.confirmFullscreenExit = true;
  }

  /** 确认后退出网页或 Edge 普通全屏，保留人员注册会话和表单。 */
  async exitFullscreen() {
    if (!this.authorized || !this.confirmFullscreenExit || this.fullscreenExiting) return;
    this.confirmFullscreenExit = false;
    this.fullscreenExiting = true;
    try {
      if (document.fullscreenElement) {
        await document.exitFullscreen();
      } else {
        const status = await waitForEdgeFullscreenExit();
        if (this.disposed || status === 'ok') return;
        switch (status) {
          case 'unsupported-page':
            this.fullscreenNotice = '请在一体机上通过 localhost 或 127.0.0.1 打开人员注册页。';
            break;
          case 'extension-error':
          case 'timeout':
            this.fullscreenNotice = '未收到 Edge 全屏扩展的响应，请重新加载 1.1.0 扩展并刷新页面，或按 F11。';
            break;
          case 'unsupported-window':
            this.fullscreenNotice = '当前窗口不是可退出的普通 F11 全屏窗口。';
            break;
          default:
            this.fullscreenNotice = 'Edge 未完成退出全屏，请按 F11。';
        }
      }
    } catch {
      if (!this.disposed) this.fullscreenNotice = '浏览器未能退出全屏，请按 Esc 或 F11。';
    } finally {
      this.fullscreenExiting = false;
    }
  }

  /** 离开页面清除管理员身份、敏感表单和迟到请求，防止下一位使用者继承管理会话。 */
  beforeDestroy() {
    this.disposed = true;
    this.cancelUserSearch();
    this.stopProgress();
    this.request.cancel('registration page closed');
    this.newUser.password = '';
    this.newUser.confirmPassword = '';
    this.deletePassword = '';
    this.clearPasswordResetForm();
    Util.abp.auth.clearToken();
    Util.abp.utils.deleteCookie(AppConsts.authorization.encrptedAuthTokenName, Util.abp.appPath);
    this.$store.state.session.user = null;
    Util.abp.session.userId = null;
    Cookies.set('facing', '0');
    Cookies.set('userId', '0');
  }
}
</script>
<style scoped lang="less">
@import './terminal-login.less';
@import './terminal-register.less';
</style>
