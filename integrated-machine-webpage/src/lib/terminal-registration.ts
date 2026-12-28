import Ajax from './ajax';
import { CancelToken } from 'axios';

/** 管理员可选择的 WMS 人员，ID 是账号 GUID，不能用特征编号代替。 */
export interface RegistrationUser {
    /** WMS 账号 GUID。 */
    id: string;
    /** 登录账号。 */
    userName: string;
    /** 人员姓名，未维护时为空。 */
    name?: string;
    /** 账号是否已启用。 */
    isActive?: boolean;
}

/** 账号下的绑定可能包含人脸、指静脉或两者。 */
export interface RegistrationBinding {
    /** WMS 绑定主键。 */
    id: string;
    /** 已录入或预留的人脸编号。 */
    faceId?: number | null;
    /** 已录入或预留的指静脉编号。 */
    fingerId?: number | null;
    /** 是否允许通过这组特征登录。 */
    isEnabled: boolean;
}

/** 本次指静脉录入的设备进度；设备完成仍需等待原录入请求确认 WMS 绑定成功。 */
export interface RegistrationProgress {
    /** 每次录入独立生成的操作标识，防止串用上一次采集提示。 */
    operationId: string;
    /** 设备实际所处阶段或 WMS 绑定阶段。 */
    stage: string;
    /** 当前阶段应向操作人员展示的指令。 */
    message: string;
    /** 已通过同指校验的采集次数，范围为 0～6。 */
    completedSamples: number;
    /** 完成注册需要的采集总次数，固定为 6。 */
    totalSamples: number;
    /** 设备采集及写入是否已经结束，不代表 WMS 绑定完成。 */
    isComplete: boolean;
    /** 设备最终结果；尚未结束时为空。 */
    success?: boolean | null;
    /** 设备失败时的原始 SDK 错误码。 */
    sdkCode?: number | null;
}

/** 使用浏览器随机源创建 UUID，关联本次设备采集和进度查询。 */
export function createRegistrationOperationId(): string {
    const bytes = window.crypto.getRandomValues(new Uint8Array(16));
    bytes[6] = (bytes[6] & 15) | 64;
    bytes[8] = (bytes[8] & 63) | 128;
    const hex = Array.from(bytes, value => value.toString(16).padStart(2, '0')).join('');
    return hex.slice(0, 8) + '-' + hex.slice(8, 12) + '-' + hex.slice(12, 16) + '-' + hex.slice(16, 20) + '-' + hex.slice(20);
}

/** 只将已登录且具有 admin 角色的会话作为人员注册入口；实际授权仍由后端校验。 */
export function isTerminalAdmin(user: any): boolean {
    return !!user && !!user.id && Array.isArray(user.roles) && user.roles.indexOf('admin') >= 0;
}

/** 特征编号只接受 1～2147483647 的十进制整数，避免截断或溢出后绑定错误人员。 */
export function registrationIdentifier(value: string): number {
    if (!/^[1-9]\d*$/.test(value) || !Number.isSafeInteger(Number(value)) || Number(value) > 2147483647)
        throw new Error('请填写 1～2147483647 的整数特征编号。');
    return Number(value);
}

/** 沿用终端请求自行展示错误的约定，保留 Axios 的请求配置类型兼容性。 */
function requestConfig(cancelToken?: CancelToken, timeout: number = 30000) {
    return { cancelToken, timeout, terminalLogin: true };
}

/** 在建立管理员会话后由服务器确认角色和用户编辑权限。 */
export async function checkRegistrationAccess(cancelToken?: CancelToken): Promise<void> {
    await Ajax.get('/api/terminal-registration/access', requestConfig(cancelToken));
}

/** 分页查找已有 WMS 人员，避免一次加载全部账号。 */
export async function searchRegistrationUsers(filter: string, pageIndex: number, cancelToken: CancelToken): Promise<any> {
    const result = await Ajax.post('/api/terminal-registration/users/search', { filter, pageIndex, pageSize: 20 },
        requestConfig(cancelToken));
    return result.data;
}

/** 获取可分配角色，密码和账号创建规则沿用 WMS。 */
export async function registrationRoles(cancelToken: CancelToken): Promise<any[]> {
    const result = await Ajax.get('/api/terminal-registration/roles', requestConfig(cancelToken));
    return result.data.items || [];
}

/** 创建人员账号；成功后由调用方选中该账号继续录入，不重复创建。 */
export async function createRegistrationUser(input: any, cancelToken: CancelToken): Promise<RegistrationUser> {
    const result = await Ajax.post('/api/terminal-registration/users', input, requestConfig(cancelToken));
    return result.data;
}

/** 提交当前管理员密码确认删除指定账号，密码仅放在请求体内。 */
export async function deleteRegistrationUser(userId: string, password: string, cancelToken: CancelToken): Promise<void> {
    await Ajax.post('/api/terminal-registration/users/' + encodeURIComponent(userId) + '/delete',
        { password }, requestConfig(cancelToken));
}

/** 使用管理员凭证为已选人员重设 WMS 密码。 */
export async function resetRegistrationPassword(userId: string, administratorPassword: string, newPassword: string,
    cancelToken: CancelToken): Promise<void> {
    await Ajax.post('/api/terminal-registration/users/' + encodeURIComponent(userId) + '/reset-password',
        { administratorPassword, newPassword }, requestConfig(cancelToken));
}

/** 读取账号当前的绑定及停用预留记录，供管理员核对录入结果。 */
export async function registrationBindings(userId: string, cancelToken: CancelToken): Promise<RegistrationBinding[]> {
    const result = await Ajax.get('/api/Users/' + encodeURIComponent(userId) + '/biometric-bindings',
        requestConfig(cancelToken));
    return result.data;
}

/** 通过 WMS 删除所选绑定中的一种特征，设备编号由服务端校验并取得。 */
export async function deleteRegistrationFeature(userId: string, bindingId: string, method: 'face' | 'vein', cancelToken: CancelToken): Promise<void> {
    await Ajax.delete('/api/terminal-registration/users/' + encodeURIComponent(userId) + '/bindings/'
        + encodeURIComponent(bindingId) + '/' + method, requestConfig(cancelToken, 130000));
}

/** 服务端自动分配人脸或指静脉编号并完成录入绑定；编号参数仅兼容旧调用方，不再发送。 */
export async function enrollRegistrationUser(userId: string, method: string, identifier: number | undefined,
    imageData: string, cancelToken: CancelToken, operationId?: string): Promise<any> {
    const result = await Ajax.post('/api/terminal-registration/users/' + encodeURIComponent(userId) + '/enroll',
        { method, imageData, operationId }, requestConfig(cancelToken, 250000));
    return result.data;
}

/** 通过 WMS 授权查询真实采集提示，不向浏览器开放设备服务地址。 */
export async function registrationProgress(userId: string, operationId: string, cancelToken: CancelToken): Promise<RegistrationProgress> {
    const result = await Ajax.get('/api/terminal-registration/users/' + encodeURIComponent(userId)
        + '/enroll-progress/' + encodeURIComponent(operationId), requestConfig(cancelToken, 8000));
    return result.data;
}

/** 优先显示服务器业务错误；超时时提醒核对状态，避免自动重试不可撤销的设备操作。 */
export function registrationError(error: any): string {
    if (error && error.response) {
        if (error.response.status === 404) return '人员注册接口未找到（404），请更新并重启 WMS 后端，确认已包含人员注册功能。';
        if (error.response.status === 401 || error.response.status === 403) return '管理员会话已失效或权限不足，请返回操作台重新登录。';
        const data = error.response.data;
        if (data && data.error && data.error.message) return data.error.message;
    }
    if (error && error.code === 'ECONNABORTED') return '操作响应超时，请先查询人员或绑定状态、核查设备日志，再决定是否重试。';
    return error && error.message ? error.message : '操作未完成，请检查服务连接。';
}

/** 将 Identity 返回的账号或密码校验说明转为中文，兼容多项合并返回的规则。 */
export function registrationUserError(error: any, fallback?: string): string {
    const message = registrationError(error);
    const translations: Array<{ pattern: RegExp; text: string }> = [
        { pattern: /Passwords must have at least one non[ -]alphanumeric character\.?/gi, text: '密码必须至少包含一个特殊字符。' },
        { pattern: /Passwords must have at least one uppercase \('A'-'Z'\)\.?/gi, text: '密码必须至少包含一个大写字母（A-Z）。' },
        { pattern: /Passwords must have at least one lowercase \('a'-'z'\)\.?/gi, text: '密码必须至少包含一个小写字母（a-z）。' },
        { pattern: /Passwords must have at least one digit \('0'-'9'\)\.?/gi, text: '密码必须至少包含一个数字（0-9）。' },
        { pattern: /Passwords must be at least (\d+) characters\.?/gi, text: '密码长度不能少于 $1 个字符。' },
        { pattern: /Passwords must use at least (\d+) different characters\.?/gi, text: '密码必须至少包含 $1 个不同的字符。' },
        { pattern: /User name '[\s\S]*?' is already taken\.?/gi, text: '该登录账号已被使用，请更换账号。' },
        { pattern: /Email '[\s\S]*?' is already taken\.?/gi, text: '该邮箱已被使用，请更换邮箱。' },
        { pattern: /Email '[\s\S]*?' is invalid\.?/gi, text: '邮箱格式不正确，请重新填写。' },
        { pattern: /User name '[\s\S]*?' is invalid, can only contain letters or digits\.?/gi, text: '登录账号格式不正确，请使用系统允许的字母、数字或字符。' },
        { pattern: /The (?:UserName|User name) field is required\.?/gi, text: '请填写登录账号。' },
        { pattern: /The Name field is required\.?/gi, text: '请填写姓名。' },
        { pattern: /The Password field is required\.?/gi, text: '请填写初始密码。' },
        { pattern: /The Email field is not a valid e-mail address\.?/gi, text: '邮箱格式不正确，请重新填写。' }
    ];
    const messages: string[] = [];
    let remaining = message;
    translations.forEach(rule => {
        remaining = remaining.replace(rule.pattern, (...match: any[]) => {
            const translated = rule.text.replace('$1', match[1]);
            if (messages.indexOf(translated) < 0) messages.push(translated);
            return '';
        });
    });
    remaining = remaining.replace(/^[\s.,;，。；]+|[\s.,;，。；]+$/g, '');
    // 保留服务端已有的中文业务提示；未知英文错误使用中文提示，不向用户展示英文异常。
    if (remaining) messages.push(/[\u4e00-\u9fff]/.test(remaining)
        ? remaining : (fallback || '新增人员失败，请检查填写内容；如仍无法创建，请联系管理员查看服务日志。'));
    return messages.join('') || fallback || '新增人员失败，请检查填写内容后重试。';
}
