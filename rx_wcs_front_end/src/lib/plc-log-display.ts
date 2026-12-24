import { decodePlcFeedback } from './plc-tag-display';

const gantryCommands = new Set([
  'LMInPickCmd', 'LMInPlaceCmd', 'LMOutPickCmd', 'LMOutPlaceCmd',
  'LMMovePickCmd', 'LMMovePlaceCmd', 'LMToZeroPosCmd', 'LMToSafePosCmd', 'LMReadCellCmd'
]);

/** 从历史调度日志中提取已知设备的 DB502 反馈。格式异常或来源不明确时保留整条原文。 */
export function formatPlcLogFeedback(message: string) {
  const command = /执行命令\s*[:：]\s*(\w+)/.exec(message)?.[1];
  if (!command) return;
  const device = command === 'OpenDoorCmd' ? 'door' : gantryCommands.has(command) ? 'gantry' : undefined;
  if (!device) return;

  const feedback = /收到\s*PLC\s*反馈\s*[:：]\s*([^()（）\r\n]+)/i.exec(message);
  if (!feedback) return;
  const raw = feedback[1].trim();
  const fields = decodePlcFeedback(raw, device);
  if (!fields.length) return;

  let before = message.slice(0, feedback.index);
  let after = message.slice(feedback.index + feedback[0].length);
  if ((before.endsWith('(') && after.startsWith(')')) || (before.endsWith('（') && after.startsWith('）'))) {
    before = before.slice(0, -1);
    after = after.slice(1);
  }
  return { message: before + after, label: device === 'gantry' ? '龙门 PLC 反馈' : '柜门 PLC 反馈', fields, raw };
}
