using System.Collections;
using Volo.Abp.DependencyInjection;
using Wcs.PlcTool;

namespace Wcs.Jobs.JobCmds;

public class CheckMessage
{
    /// <summary>本次下发命令的物理列、面、层，用于核对 PLC 实际反馈。</summary>
    public (ushort Column, ushort Face, ushort Layer) Rack { get; }
    public string OrderCode { get; set; }

    /// <summary>盘点命令发出前读取的 PLC 计数基线。</summary>
    public PlcInventorySnapshot Baseline { get; }

    /// <summary>盘点数据缺失时交给调度工步显示的原因。</summary>
    public volatile string Error;

    /// <summary>PLC 已确认任务结束，且 WCS 已保存本次所有库位的扫描结果。</summary>
    public volatile bool Completed;

    public CheckMessage((ushort Column, ushort Face, ushort Layer) rack, string orderCode, PlcInventorySnapshot baseline)
    {
        Rack = rack;
        OrderCode = orderCode;
        Baseline = baseline;
    }
}

public class CheckMsgQHelper : ISingletonDependency
{
    private readonly Queue mQueue;
    private readonly object mlocker;

    public CheckMsgQHelper()
    {
        mQueue = new Queue();
        mlocker = new object();
    }

    /// <summary>登记当前扫描段及发令前的计数，用于区分前一段的残留反馈。</summary>
    public bool SendMessage(CheckMessage message, out string errMsg)
    {
        lock (mlocker)
        {
            errMsg = string.Empty;

            if (string.IsNullOrEmpty(message.OrderCode))
            {
                errMsg = "盘点消息中的orderCode不能为空";
                return false;
            }

            if (mQueue.Count > 0)
            {
                errMsg = "当前还存在盘点消息未处理完";
                return false;
            }

            mQueue.Enqueue(message);
            return true;
        }
    }

    public CheckMessage GetMessage()
    {
        lock (mlocker)
        {
            if (mQueue.Count > 0)
                return (CheckMessage)mQueue.ToArray()[0];
            return null;
        }
    }

    public void DequeueMessage()
    {
        lock (mlocker)
        {
            if (mQueue.Count > 0)
                mQueue.Dequeue();
        }
    }
}
