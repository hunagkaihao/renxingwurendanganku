import type { PlcTag } from '../types/wcs';

interface DisplayField {
  label: string;
  value: string | number;
}

interface TagDisplay {
  label: string;
  fields: DisplayField[];
}

const functions: Record<number, string> = {
  1: '回零点', 2: '出库取档', 3: '出库放档', 4: '盘库', 5: '回避让位',
  7: '入库取档', 8: '入库放档', 10: '开锁', 11: '移库取档', 12: '移库放档'
};
const states = { 0: '初始状态', 1: '执行中', 2: '执行完成' };
const faces = { 1: '左面', 2: '右面' };
const frameLabels: Record<string, string> = {
  Lm_Cmd: '龙门命令', Lm_Response: '龙门反馈', InventorySnapshot: '盘库快照'
};
const doorSignals: Record<string, { label: string; meanings: Record<number, string> }> = {
  Status: { label: '门锁传感器', meanings: { 0: '未关到位', 1: '关门到位' } },
  Cmd: { label: '上位机手动开门', meanings: { 0: '无请求', 1: '有请求' } },
  WindowHasArchive: { label: '窗口档案盒检测', meanings: { 0: '无档案', 1: '有档案' } }
};
const scalarTags: Record<string, { label: string; meanings?: Record<number, string> }> = {
  Lm_State: { label: '龙门状态', meanings: { 0: '非空闲', 1: '空闲' } },
  Lm_Zero: { label: '龙门原点', meanings: { 0: '不在原点', 1: '在原点' } },
  EmergencyStop: { label: '急停状态', meanings: { 0: '急停中', 1: '正常' } },
  Mover_Pos: { label: '移栽安全', meanings: { 1: '伸出位', 2: '缩回位' } },
  Lm_SafePos: { label: '龙门安全', meanings: { 0: '不在避让位', 1: '在避让位' } },
  Mjj_SafePos: { label: '密集架安全', meanings: { 0: '禁止进入', 1: '允许运行进入' } },
  HeartBeatFromPlc: { label: 'PLC → WCS 心跳计数' },
  HeartBeatToPlc: { label: 'WCS → PLC 心跳', meanings: { 0: '低电平', 1: '高电平' } },
  CellChkFinished: { label: '盘库当前库位完成计数' },
  RackColumnChked: { label: '盘库当前列号' },
  FaceNoChked: { label: '盘库当前面号', meanings: faces },
  LayerNoChked: { label: '盘库当前层号' },
  SectionNoChked: { label: '盘库当前节号' },
  ColNoChked: { label: '盘库当前位号' },
  BarcodeChked: { label: '盘库当前样品码' },
  AllCheckFinished: { label: '盘库任务完成计数' }
};

/** 保留原始数值，只有协议已定义的取值才附加中文含义。 */
function describe(value: number, meanings: Record<number, string>): string | number {
  return meanings[value] === undefined ? value : `${value}（${meanings[value]}）`;
}

/** 查找标量点位的中文名称及取值，与点位监控和订单详情共用。 */
function describeSignal(name: string, raw: string): TagDisplay | undefined {
  const doorPoint = /^(Status|Cmd|WindowHasArchive)_(\d+)$/.exec(name);
  const definition = doorPoint ? doorSignals[doorPoint[1]] : scalarTags[name];
  if (!definition) return;

  const label = doorPoint ? `柜门 ${doorPoint[2]} ${definition.label}` : definition.label;
  const value = raw.trim().toLowerCase();
  if (!definition.meanings || !/^(true|false|\d+)$/.test(value)) return { label, fields: [] };
  const number = value === 'true' ? 1 : value === 'false' ? 0 : Number(value);
  return { label, fields: [{ label: '', value: describe(number, definition.meanings) }] };
}

/** 解释调度前提的实测值和目标值，保留未知点位和其他原始执行信息。 */
export function formatPlcConditionInfo(message: string): string {
  return message.replace(/[\w-]+\.([\w-]+)为([^，,。；;\r\n]+)[，,]\s*非目标值([^，,。；;\r\n]+)/g,
    (original, name: string, actual: string, expected: string) => {
      const reading = describeSignal(name, actual);
      if (!reading) return original;
      const target = describeSignal(name, expected);
      return `${reading.label}当前为${reading.fields[0]?.value ?? actual}，要求${target?.fields[0]?.value ?? expected}`;
    });
}

/** 按监控接口的十进制字节列表读取整帧，字节数或格式异常时交由页面显示原值。 */
function readFrame(raw: string, length: number): DataView | undefined {
  const bytes = raw.split(',');
  if (bytes.length !== length || bytes.some(byte => !/^\d{1,3}$/.test(byte.trim()) || Number(byte) > 255)) {
    return;
  }
  return new DataView(Uint8Array.from(bytes, Number).buffer);
}

/** 解析新版 DB500、DB501、DB502 的固定长度帧，PLC 多字节字段使用大端。 */
function decodeFrame(name: string, raw: string): DisplayField[] {
  const isCommand = name === 'Lm_Cmd';
  const isInventory = name === 'InventorySnapshot';
  const frame = readFrame(raw, isCommand ? 28 : isInventory ? 11 : 12);
  if (!frame) return [];
  const word = (offset: number) => frame.getUint16(offset);

  if (isCommand) {
    const inventory = word(0) === 4;
    return [
      { label: '功能码', value: describe(word(0), functions) },
      { label: '任务号', value: word(2) },
      { label: '密集架列号', value: word(4) },
      { label: '密集架面号', value: describe(word(6), faces) },
      { label: '密集架层号', value: word(8) },
      { label: '密集架节号', value: word(10) },
      { label: '密集架位号', value: word(12) },
      { label: '产品号', value: word(14) },
      { label: inventory ? '终点排号' : '缓存编号', value: word(16) },
      { label: inventory ? '终点层号' : '门锁编号', value: word(18) },
      { label: inventory ? '终点节号' : '备用', value: word(20) },
      { label: inventory ? '终点位号' : '档案条码高位', value: word(22) },
      { label: inventory ? '终点产品号' : '档案条码低位', value: word(24) },
      { label: 'CRC校验', value: word(26) }
    ];
  }
  if (isInventory) {
    return [
      { label: '当前库位完成计数', value: frame.getUint8(0) },
      { label: '当前列号', value: frame.getUint8(1) },
      { label: '当前面号', value: describe(frame.getUint8(2), faces) },
      { label: '当前层号', value: frame.getUint8(3) },
      { label: '当前节号', value: frame.getUint8(4) },
      { label: '当前位号', value: frame.getUint8(5) },
      { label: '当前样品码', value: frame.getInt32(6) },
      { label: '盘库任务完成计数', value: frame.getUint8(10) }
    ];
  }
  if (name === 'Lm_Response') {
    return [
      { label: '命令反馈', value: describe(word(0), functions) },
      { label: '任务反馈', value: word(2) },
      { label: '状态反馈', value: describe(word(4), states) },
      { label: '二维码编码', value: frame.getUint32(6) },
      { label: 'CRC校验', value: word(10) }
    ];
  }
  return [
    { label: '任务类型', value: describe(word(0), functions) },
    { label: '任务号', value: word(2) },
    { label: '任务状态', value: describe(word(4), states) },
    { label: '备用2', value: word(6) },
    { label: '备用3', value: word(8) },
    { label: 'CRC校验', value: word(10) }
  ];
}

/** 解码日志中的 DB502 原始反馈，与点位监控使用相同的字段定义。 */
export function decodePlcFeedback(raw: string, device: 'gantry' | 'door'): DisplayField[] {
  return decodeFrame(device === 'gantry' ? 'Lm_Response' : 'Door_Response', raw);
}

/** 为实时和初始点位数据生成同样的中文说明，未知点位保留原显示。 */
export function formatPlcTag(tag: PlcTag): TagDisplay | undefined {
  const name = tag.monitorTagName.split('.').at(-1) ?? '';
  const raw = tag.monitorTagValue ?? '';
  const readable = tag.monitorTagQuality !== 'Bad';
  const doorFrame = /^Door(11\d{3}|\d{1,3})_(Cmd|Response)$/.exec(name);
  const doorCode = doorFrame && (doorFrame[1].length === 5 ? doorFrame[1] : 12000 + Number(doorFrame[1]));
  const frameLabel = doorFrame ? `柜门 ${doorCode} ${doorFrame[2] === 'Cmd' ? '命令' : '反馈'}` : frameLabels[name];
  if (frameLabel) return { label: frameLabel, fields: readable ? decodeFrame(name, raw) : [] };

  return describeSignal(name, readable ? raw : '');
}
