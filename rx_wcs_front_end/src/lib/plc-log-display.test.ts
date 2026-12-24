import { describe, expect, it } from 'vitest';
import { formatPlcLogFeedback } from './plc-log-display';

describe('日志中的 PLC 反馈', () => {
  it('拆解截图中的回零完成报文并保留原始字节', () => {
    const message = '调度任务631（对应订单417，当前Job：2921，执行命令：LMToZeroPosCmd），设备执行完成';
    const raw = '0,1,11,105,0,2,0,0,0,0,0,0';
    expect(formatPlcLogFeedback(`${message}(收到Plc反馈：${raw})`)).toEqual({
      message,
      label: '龙门 PLC 反馈',
      raw,
      fields: [
        { label: '命令反馈', value: '1（回零点）' },
        { label: '任务反馈', value: 2921 },
        { label: '状态反馈', value: '2（执行完成）' },
        { label: '二维码编码', value: 0 },
        { label: 'CRC校验', value: 0 }
      ]
    });
  });

  it('用柜门反馈布局解释开锁报文', () => {
    const feedback = formatPlcLogFeedback('执行命令: OpenDoorCmd），设备执行完成（收到 PLC 反馈: 0,10,0,50,0,2,0,3,0,4,0,0）');
    expect(feedback).toMatchObject({
      label: '柜门 PLC 反馈',
      fields: expect.arrayContaining([
        { label: '任务类型', value: '10（开锁）' },
        { label: '任务号', value: 50 },
        { label: '备用2', value: 3 },
        { label: '备用3', value: 4 }
      ])
    });
  });

  it('未识别命令、非反馈数字和损坏报文均保留原日志', () => {
    expect(formatPlcLogFeedback('执行命令：MoverCmd，收到Plc反馈：0,1,11,105,0,2,0,0,0,0,0,0')).toBeUndefined();
    expect(formatPlcLogFeedback('执行命令：LMToZeroPosCmd，收到Plc反馈：0,1,11,105,0,256,0,0,0,0,0,0')).toBeUndefined();
    expect(formatPlcLogFeedback('执行命令：LMToZeroPosCmd，收到Plc反馈：0,1,11,105,0,2,0,0,0,0,0,0,0')).toBeUndefined();
    expect(formatPlcLogFeedback('执行命令：LMToZeroPosCmd，调试值：0,1,11,105,0,2,0,0,0,0,0,0')).toBeUndefined();
  });
});
