import Ajax from './ajax';
import { CancelToken } from 'axios';

/** 留样入库或普通取样出库。 */
export type SampleDirection = 'in' | 'out';

/** 当前 WMS 任务的终端展示字段，条码保持服务端返回的完整值。 */
export interface SampleTask {
    /** WMS 任务主键，开门授权必须使用此值。 */
    id: number;
    /** 实物条码，不是基础物料编码。 */
    materialBarcode: string;
    /** 留样任务的物料编码，历史任务可能缺失。 */
    materialCode?: string;
    /** 留样规格码，ML 为膜料，LL 为粒料。 */
    materialType?: 'ML' | 'LL';
    /** 业务任务类型，例如 NPFullStockIn、NPSortStockOut。 */
    taskTypeCodeString: string;
    /** 服务端任务状态，不根据按钮点击推算。 */
    taskStatusString: string;
    /** 入库时通常为柜门编码，出库时为货架库位编码。 */
    startCellCode: string;
    /** 入库时为货架库位编码，出库时通常为柜门编码。 */
    endCellCode: string;
    /** 放料预约等待开门、等待关门或已满足下发条件。 */
    sampleDepositPhase?: string;
    /** 当前放料检查读取到的关门到位信号。 */
    sampleDepositDoorClosed?: boolean;
    /** 当前放料检查读取到的窗口有料信号。 */
    sampleDepositHasArchive?: boolean;
}

/** 库位接口返回的柜门或在库样品；柜门 ID 和编码均取自服务端。 */
export interface SampleCell {
    /** 库位主键，用作列表标识。 */
    id: number;
    /** 设备柜门或货架库位编码。 */
    cellCode: string;
    /** 库位可读名称，可为空。 */
    cellName: string;
    /** Station 为柜门，Cell 为货架库位。 */
    cellType: string;
    /** 已配置的物料规格代码。 */
    cellModel: string;
    /** 库存查询中的完整实物条码，柜门清单通常为空。 */
    materialBarcode: string;
    /** 库存查询中实物登记的样品名称。 */
    sampleName?: string;
    /** 库存查询中的物料编码，可为空。 */
    materialCode: string;
    /** 在库样品的物料规格码。 */
    materialType?: string;
    /** 在库样品登记的有效期，数值以天为单位。 */
    retentionPeriod?: string;
    /** WMS 计算的剩余天数，不足一天向上取整，0 表示已到期，空值表示无法计算。 */
    remainingRetentionDays?: number | null;
    /** 在库样品的入库时间，使用 WMS 返回的本地时间。 */
    materialInDate?: string;
    /** Enable 才可用于业务分配。 */
    runStatus: string;
    /** 用于筛选空闲货架的库位状态。 */
    cellStatus: string;
    /** 所属仓库主键。 */
    warehouseId: number;
}

/** 实体窗口的台面编号和 WMS 柜门记录。未配置的门保留原槽位。 */
export interface SampleWindow {
    number: number;
    code: string;
    station: SampleCell | null;
}

/** 从设备正面看，每排从左到右编号，左右两组之间为控制面板。 */
export interface SampleWindowRow {
    title: string;
    left: SampleWindow[];
    right: SampleWindow[];
}

/** 按固定门号绑定 WMS 返回的记录，旧测试号、名称尾号和缺门均不改变位置。 */
export function sampleWindowRows(stations: SampleCell[]): SampleWindowRow[] {
    const byCode = new Map(stations.map(station => [station.cellCode, station] as [string, SampleCell]));
    return [
        { title: '上排窄窗', first: 1, sideCount: 5 },
        { title: '中排方窗', first: 11, sideCount: 3 },
        { title: '下排方窗', first: 17, sideCount: 3 }
    ].map(row => {
        const makeSide = (first: number) => Array.from({ length: row.sideCount }, (_, index) => {
            const number = first + index;
            const code = String(12000 + number);
            return { number, code, station: byCode.get(code) || null };
        });
        return { title: row.title, left: makeSide(row.first), right: makeSide(row.first + row.sideCount) };
    });
}

/** 与后端 TaskStatus 枚举顺序一致，仅在字符串字段缺失时兼容数值状态。 */
const statusNames = ['WaitingExecute', 'OrderCatched', 'Executing', 'Cancel', 'Error', 'Complete',
    'ExceptionComplete', 'WaitingConfirm', 'LogicFinish', 'LogicError', 'StationOpen', 'StationClose',
    'CabinetWait', 'CabinetComplete', 'RobotWait', 'RobotComplete', 'RobotPick', 'RobotPlace',
    'CompeleteRequest', 'TaskDeleteRequest'];
/** 终端接口返回的前三种任务类型：留样、普通取样、排序取样。 */
const typeNames = ['NPFullStockIn', 'NPSortStockOut', 'HPSortStockOut'];

/** 请求由页面展示错误，取消或离开页面时不弹出全局错误对话框。 */
function requestConfig(cancelToken?: CancelToken): any {
    return { cancelToken, terminalWorkflow: true };
}

/** 只去掉扫码前后空白，保留字母、连接符及任意长度的合法业务条码。 */
export function sampleBarcode(value: string): string {
    return (value || '').trim();
}

/** 校验并适配新版直接返回的任务对象，拒绝把旧 result 包装当作成功任务。 */
export function sampleTask(value: any): SampleTask {
    if (!value || !Number.isInteger(value.id) || value.id <= 0 ||
        (value.materialBarcode != null && typeof value.materialBarcode !== 'string')) {
        throw new Error('任务响应格式不正确，请刷新后核对任务。');
    }
    return {
        id: value.id,
        materialBarcode: value.materialBarcode || '',
        ...(typeof value.materialCode === 'string' && value.materialCode ? { materialCode: value.materialCode } : {}),
        ...(value.materialType === 'ML' || value.materialType === 'LL' ? { materialType: value.materialType } : {}),
        taskTypeCodeString: value.taskTypeCodeString || typeNames[value.taskTypeCode] || 'Unknown',
        taskStatusString: value.taskStatusString || statusNames[value.taskStatus] || 'Unknown',
        startCellCode: value.startCellCode || '',
        endCellCode: value.endCellCode || '',
        ...(value.sampleDepositPhase ? { sampleDepositPhase: value.sampleDepositPhase } : {}),
        ...(typeof value.sampleDepositDoorClosed === 'boolean' ? { sampleDepositDoorClosed: value.sampleDepositDoorClosed } : {}),
        ...(typeof value.sampleDepositHasArchive === 'boolean' ? { sampleDepositHasArchive: value.sampleDepositHasArchive } : {})
    };
}

/** 根据服务端业务类型区分两种操作，不混入另一方向的任务。 */
export function sampleTaskMatches(task: SampleTask, direction: SampleDirection): boolean {
    return direction === 'in' ? task.taskTypeCodeString === 'NPFullStockIn'
        : ['NPSortStockOut', 'HPSortStockOut'].indexOf(task.taskTypeCodeString) >= 0;
}

/** 正常或异常终结的任务不再显示设备操作按钮。 */
export function sampleTaskEnded(task: SampleTask): boolean {
    return ['Complete', 'Cancel', 'ExceptionComplete', 'LogicFinish', 'LogicError'].indexOf(task.taskStatusString) >= 0;
}

/** 将真实状态映射为五步进度；错误、取消和未知状态不冒充已完成。 */
export function sampleTaskStep(task: SampleTask | null, direction: SampleDirection): number {
    if (!task) return -1;
    switch (task.taskStatusString) {
        case 'WaitingExecute': return 0;
        case 'OrderCatched': return 1;
        case 'StationOpen': case 'StationClose': case 'WaitingConfirm': return direction === 'in' ? 1 : 3;
        case 'Executing': case 'CabinetWait': return 2;
        case 'CabinetComplete': case 'RobotWait': case 'RobotComplete': case 'RobotPick': case 'RobotPlace': return 3;
        case 'Complete': return 4;
        default: return -1;
    }
}

/** WMS 状态文案，未知状态保留原值供管理员核对。 */
export function sampleTaskLabel(task: SampleTask): string {
    const labels: { [key: string]: string } = {
        WaitingExecute: '等待下发', OrderCatched: '设备已接单', Executing: '设备执行中',
        Cancel: '已取消', Error: '设备异常', Complete: '任务完成', ExceptionComplete: '异常结束',
        WaitingConfirm: '等待确认', LogicFinish: '逻辑结束', LogicError: '逻辑异常',
        StationOpen: '柜门打开', StationClose: '柜门关闭', CabinetWait: '密集柜开启中',
        CabinetComplete: '密集柜已开启', RobotWait: '机械手处理中', RobotComplete: '机械手处理结束',
        RobotPick: '机械手抓取中', RobotPlace: '机械手放入中',
        CompeleteRequest: '等待强制完成', TaskDeleteRequest: '等待取消'
    };
    return labels[task.taskStatusString] || '未知状态：' + task.taskStatusString;
}

/** 从 WMS appsettings 读取留样刷新间隔并换算为毫秒，无效值使用 60 秒。 */
export async function readRetentionRefreshInterval(cancelToken?: CancelToken): Promise<number> {
    const response = await Ajax.get('/api/StockTasks/retentionRefreshInterval', requestConfig(cancelToken));
    const seconds = response.data;
    return Number.isInteger(seconds) && seconds >= 1 && seconds <= 86400 ? seconds * 1000 : 60000;
}

/** 从 WMS appsettings 读取取样刷新间隔并换算为毫秒，无效值使用 60 秒。 */
export async function readSamplingRefreshInterval(cancelToken?: CancelToken): Promise<number> {
    const response = await Ajax.get('/api/StockTasks/samplingRefreshInterval', requestConfig(cancelToken));
    const seconds = response.data;
    return Number.isInteger(seconds) && seconds >= 1 && seconds <= 86400 ? seconds * 1000 : 60000;
}

/** 读取新版终端任务数组，保持 HTTP 方法和响应结构与 WMS 一致。 */
export async function readSampleTasks(cancelToken?: CancelToken): Promise<SampleTask[]> {
    const response = await Ajax.post('/api/StockTasks/allInOutTask', {}, requestConfig(cancelToken));
    if (!Array.isArray(response.data)) throw new Error('任务列表响应格式不正确。');
    return response.data.map(sampleTask).sort((a, b) => b.id - a.id);
}

/** 完成任务会从活动清单软删除，按完整条码查询当前任务的真实终态。 */
export async function readSampleTaskHistory(barcode: string, cancelToken?: CancelToken): Promise<SampleTask[]> {
    const response = await Ajax.post('/api/StockTasks/page', {
        filter: sampleBarcode(barcode), pageIndex: 1, pageSize: 20
    }, requestConfig(cancelToken));
    if (!response.data || !Array.isArray(response.data.items)) throw new Error('任务状态查询响应格式不正确。');
    return response.data.items.map(sampleTask).filter(task => task.materialBarcode === sampleBarcode(barcode));
}

/** 读取 WMS 登记的柜门和库位，供各页面按业务状态筛选。 */
export async function readSampleCells(cancelToken?: CancelToken): Promise<SampleCell[]> {
    const response = await Ajax.post('/api/Cells/all', {}, requestConfig(cancelToken));
    if (!response.data || !Array.isArray(response.data.items)) throw new Error('柜门和库位清单响应格式不正确。');
    return response.data.items;
}

/** 一次读取实际柜门和用于留样选择的空闲货架库位。 */
export async function readSampleLocations(cancelToken?: CancelToken): Promise<{ stations: SampleCell[], rackCells: SampleCell[] }> {
    const cells = await readSampleCells(cancelToken);
    return {
        stations: cells.filter(cell => cell.cellType === 'Station'),
        rackCells: cells.filter(cell => cell.cellType === 'Cell' && cell.warehouseId === 1 &&
            cell.runStatus === 'Enable' && cell.cellStatus === 'Nohave' && !sampleBarcode(cell.materialCode))
    };
}

/** 从 WMS 库位保留原始编码，并把五段数字转换成下拉选项的显示值。 */
export function rackLocations(cells: SampleCell[]) {
    return cells.filter(cell => /^(?:\d+-){4}\d+$/.test(cell.cellCode))
        .map(cell => ({ code: cell.cellCode, parts: cell.cellCode.split('-').map(part => String(Number(part))) }));
}

/** 取得每段可选数字，只保留与前面各段匹配的实际库位。 */
export function rackOptions(locations: ReturnType<typeof rackLocations>, selection: string[]) {
    return selection.map((_, index) => {
        const prefix = selection.slice(0, index);
        const matches = locations.filter(location => prefix.every((part, previous) => location.parts[previous] === part));
        return Array.from(new Set(matches.map(location => location.parts[index]))).sort((left, right) => Number(left) - Number(right));
    });
}

/** 五段选择唯一对应一个库位时，返回 WMS 原始库位码。 */
export function selectedRackCode(locations: ReturnType<typeof rackLocations>, selection: string[]): string {
    const matches = locations.filter(location => location.parts.every((part, index) => part === selection[index]));
    return matches.length === 1 ? matches[0].code : '';
}

/** 按库位编码、库位名称或实物条码关键字分页读取在库样品。 */
export async function readSampleInventory(filter: string, pageIndex: number, cancelToken?: CancelToken): Promise<{ items: SampleCell[], totalCount: number }> {
    const response = await Ajax.post('/api/Cells/inventory/page', {
        filter: filter.trim(), pageIndex, pageSize: 10
    }, requestConfig(cancelToken));
    if (!response.data || !Array.isArray(response.data.items) || typeof response.data.totalCount !== 'number') {
        throw new Error('库存查询响应格式不正确。');
    }
    return response.data;
}

/** 扫码留样；可指定柜门和目标货架库位，留空时由 WMS 分配。 */
export async function dispatchSampleIn(barcode: string, cancelToken?: CancelToken, cellModel?: 'ML' | 'LL' | '', startStationCode?: string, endCellCode?: string): Promise<void> {
    const code = sampleBarcode(barcode);
    if (!code) throw new Error('请扫描或输入完整物料条码。');
    const target = (endCellCode || '').trim();
    const query = 'materialBoxBarcode=' + encodeURIComponent(code) + (cellModel ? '&cellModel=' + cellModel : '') +
        (startStationCode ? '&startStationCode=' + encodeURIComponent(startStationCode) : '') +
        (target ? '&endCellCode=' + encodeURIComponent(target) : '');
    const response = await Ajax.post('/api/StockTasks/scanAndDispatchToWCS?' + query, {}, requestConfig(cancelToken));
    if (response.data !== true) throw new Error('留样下发未确认成功，请刷新任务后核对。');
}

/** 预留留样点位并请求开门，留空类型时由 WMS 校验完整扫码值。 */
export async function beginSampleDeposit(barcode: string, model: 'ML' | 'LL' | '', startStationCode: string, endCellCode: string, cancelToken?: CancelToken, isUrgent = false): Promise<SampleTask> {
    const query = new URLSearchParams({ materialBoxBarcode: model ? sampleBarcode(barcode) : barcode });
    if (model) query.set('cellModel', model);
    if (startStationCode) query.set('startStationCode', startStationCode);
    if (endCellCode.trim()) query.set('endCellCode', endCellCode.trim());
    if (isUrgent) query.set('isUrgent', 'true');
    const response = await Ajax.post('/api/StockTasks/sampleDeposit/begin?' + query.toString(), {}, requestConfig(cancelToken));
    return sampleTask(response.data);
}

/** 检查柜门信号并推进入库。手动确认在 PLC 模拟下先关闭预约柜门。 */
export async function advanceSampleDeposit(taskId: number, cancelToken?: CancelToken, manualConfirmation = false): Promise<SampleTask> {
    const url = '/api/StockTasks/sampleDeposit/advance?taskId=' + taskId + (manualConfirmation ? '&manualConfirmation=true' : '');
    const response = await Ajax.post(url, {}, requestConfig(cancelToken));
    return sampleTask(response.data);
}

/** 取消尚未下发的留样预约并读取服务端确认后的状态。 */
export async function cancelSampleDeposit(taskId: number, cancelToken?: CancelToken): Promise<SampleTask> {
    const response = await Ajax.post('/api/StockTasks/sampleDeposit/cancel?taskId=' + taskId, {}, requestConfig(cancelToken));
    return sampleTask(response.data);
}

/** 提交确认的预约号和柜门编码，供 WMS 核对预约当前所分配的柜门。 */
export async function openReservedSampleDoor(taskId: number, doorCode: string, cancelToken?: CancelToken): Promise<SampleTask> {
    if (!Number.isInteger(taskId) || taskId <= 0) throw new Error('请选择有效的留样预约。');
    const query = 'taskId=' + taskId + '&doorCode=' + encodeURIComponent(doorCode);
    const response = await Ajax.post('/api/StockTasks/sampleDeposit/openReservedDoor?' + query, {}, requestConfig(cancelToken));
    return sampleTask(response.data);
}

/** 普通取样按条码或库位定位，可指定取样窗口，留空时由 WMS 自动分配。 */
export async function dispatchSampleOut(barcode: string, cellCode: string, cancelToken?: CancelToken, endStationCode: string = '', isUrgent = false): Promise<SampleTask> {
    const materialBarcode = sampleBarcode(barcode);
    const location = cellCode.trim();
    if (!materialBarcode && !location) throw new Error('请输入物料条码、库位，或从在库样品中选择。');
    const response = await Ajax.post('/api/StockTasks/clientOutCell', {
        materialBarcode, cellCode: location, ...(endStationCode ? { endStationCode } : {}), ...(isUrgent ? { isUrgent } : {})
    }, requestConfig(cancelToken));
    return sampleTask(response.data);
}

/** 按柜门查询最新已完成的取样和当前传感器状态，供用户确认。 */
export async function readSampleOutDoorReopen(doorCode: string, cancelToken?: CancelToken): Promise<SampleTask> {
    const query = new URLSearchParams({ doorCode });
    const response = await Ajax.get('/api/StockTasks/sampleOut/reopenDoor?' + query.toString(), requestConfig(cancelToken));
    return sampleTask(response.data);
}

/** 将用户确认的任务号与门号一起提交，服务端重新核对后发送开锁请求。 */
export async function reopenSampleOutDoor(taskId: number, doorCode: string, cancelToken?: CancelToken): Promise<void> {
    const query = new URLSearchParams({ taskId: String(taskId), doorCode });
    await Ajax.post('/api/StockTasks/sampleOut/reopenDoor?' + query.toString(), {}, requestConfig(cancelToken));
}

/** 提交管理员选中的实体门号，由 WMS 授权后直接调用 WCS 手动开锁。 */
export async function openCabinetDoorManually(doorCode: string): Promise<void> {
    const query = new URLSearchParams({ doorCode });
    await Ajax.post('/api/StockTasks/manualCabinetDoor/open?' + query.toString(), {}, requestConfig());
}

/** 提交实物已放入或取走的密集架库存补录，保留完整条码。 */
export async function adjustManualInventory(barcode: string, cellCode: string, isStockIn: boolean): Promise<void> {
    const materialBarcode = sampleBarcode(barcode);
    const location = cellCode.trim();
    if (!materialBarcode || !location) throw new Error('请输入完整物料条码和密集架库位。');
    await Ajax.post('/api/StockTasks/manualInventoryAdjustment', {
        materialBarcode, cellCode: location, isStockIn
    }, requestConfig());
}

/** 按真实 WMS 任务 ID 请求开门，204 只代表请求成功，不代表设备已打开。 */
export async function authorizeSampleDoor(taskId: number, cancelToken?: CancelToken): Promise<void> {
    if (!Number.isInteger(taskId) || taskId <= 0) throw new Error('请选择有效任务。');
    await Ajax.post('/api/StockTasks/openDoor?stockId=' + taskId, {}, requestConfig(cancelToken));
}

/** 优先显示 WMS 的业务错误，保留已受理但尚未查询到状态的含义。 */
export function sampleWorkflowError(error: any): string {
    const remote = error && error.response && error.response.data && error.response.data.error;
    if (remote && remote.message) return remote.message;
    if (error && error.code === 'ECONNABORTED') return '请求超时，请先刷新任务核对结果，再决定是否重试。';
    return error && error.message ? error.message : '服务暂时不可用，请稍后重试。';
}
