import { describe, expect, it } from 'vitest';
import { formatPlcConditionInfo, formatPlcTag } from './plc-tag-display';

function display(name: string, value: string, quality = 'Good') {
  return formatPlcTag({
    monitorTagName: `Plc1.${name}`, monitorTagAddr: '', monitorTagValue: value, monitorTagQuality: quality
  });
}

describe('新版 PLC DB 块中文显示', () => {
  it('将订单工步中龙门和柜门的当前值及目标值显示为中文', () => {
    expect(formatPlcConditionInfo('Job执行前提尚未满足，Plc1.Lm_State为0，非目标值1'))
      .toBe('Job执行前提尚未满足，龙门状态当前为0（非空闲），要求1（空闲）');
    expect(formatPlcConditionInfo('Plc1.Status_12008为False，非目标值True。'))
      .toBe('柜门 12008 门锁传感器当前为0（未关到位），要求1（关门到位）。');
  });

  it('保留未定义的状态号及其他执行信息', () => {
    expect(formatPlcConditionInfo('Plc1.Lm_State为9，非目标值1'))
      .toBe('龙门状态当前为9，要求1（空闲）');
    const unknown = 'Plc1.SiteSignal为3，非目标值4';
    expect(formatPlcConditionInfo(unknown)).toBe(unknown);
    expect(formatPlcConditionInfo('设备执行完成')).toBe('设备执行完成');
  });

  it('解码柜门反馈中的大端任务号和执行状态', () => {
    expect(display('Door8_Response', '0,10,11,105,0,2,0,0,0,0,0,0')).toMatchObject({
      label: '柜门 12008 反馈',
      fields: expect.arrayContaining([
        { label: '任务类型', value: '10（开锁）' },
        { label: '任务号', value: 2921 },
        { label: '任务状态', value: '2（执行完成）' }
      ])
    });
    expect(display('Door11001_Cmd', '0,0,0,0,0,0,0,0,0,0,0,0')?.label).toBe('柜门 11001 命令');
  });

  it('区分龙门盘库命令中的复用字段，并读取反馈二维码编码', () => {
    const stock = '0,8,0,25,0,13,0,1,0,2,0,3,0,4,0,2,0,9,46,232,0,0,0,1,0,2,0,0';
    expect(display('Lm_Cmd', stock)?.fields).toContainEqual({ label: '门锁编号', value: 12008 });
    expect(display('Lm_Cmd', stock.replace('0,8,', '0,4,'))?.fields)
      .toContainEqual({ label: '终点层号', value: 12008 });
    expect(display('Lm_Response', '0,8,0,25,0,2,255,255,255,255,0,0')?.fields)
      .toContainEqual({ label: '二维码编码', value: 4294967295 });
  });

  it('解码盘库快照中的有符号样品码和两个独立计数', () => {
    expect(display('InventorySnapshot', '255,13,2,4,5,6,255,255,255,255,1')?.fields)
      .toEqual(expect.arrayContaining([
        { label: '当前库位完成计数', value: 255 },
        { label: '当前面号', value: '2（右面）' },
        { label: '当前样品码', value: -1 },
        { label: '盘库任务完成计数', value: 1 }
      ]));
  });

  it('解释现场传感器值，异常或未知数据可回退为原值', () => {
    expect(display('Status_12008', 'True')?.fields[0].value).toBe('1（关门到位）');
    expect(display('WindowHasArchive_12008', 'false')?.fields[0].value).toBe('0（无档案）');
    expect(display('Status_12008', 'True', 'Bad')?.fields).toEqual([]);
    expect(display('Door8_Response', '0,10,0,0')?.fields).toEqual([]);
    expect(display('Door8_Response', '0,10,0,0,0,,0,0,0,0,0,0')?.fields).toEqual([]);
    expect(display('OtherTag', '123')).toBeUndefined();
  });
});
