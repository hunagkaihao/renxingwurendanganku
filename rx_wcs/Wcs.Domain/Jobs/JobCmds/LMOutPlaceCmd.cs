using System;
using Wcs.ConfigTool;
using Wcs.PlcTool;
using Microsoft.Extensions.Options;
using Volo.Abp.DependencyInjection;
using Wcs.Nodes;
using Wcs.Dispatch;
using Wcs.Jobs.JobWorker;
using Wcs.Jobs.Models;
using Wcs.Tasks;
using Wcs.Tasks.Models;

namespace Wcs.Jobs.JobCmds
{
    public class LMOutPlaceCmd : IJobCmd, ITransientDependency
    {
        public IJobWorker Owner { get; set; }
        public bool JudgeResult { get; set; } = true;
        public string JobCmdNameCHS { get; set; } = string.Empty;

        private readonly IOptions<ConfigOptions> _options;
        private readonly PlcHelper _plcHelper;
        private readonly NodeManager _nodeManager;
        private readonly TaskManager _taskManager;
        private readonly JobCmdHelper _jobCmdHelper;

        private byte[] mCmdValue;
        private byte CachePos = 255;

        public LMOutPlaceCmd(
            IOptions<ConfigOptions> options,
            PlcHelper plcHelper,
            NodeManager nodeManager,
            TaskManager taskManager,
            JobCmdHelper jobCmdHelper)
        {
            _options = options;
            _plcHelper = plcHelper;
            _nodeManager = nodeManager;
            _taskManager = taskManager;
            _jobCmdHelper = jobCmdHelper;

            mCmdValue = null;
        }

        public OpResultInDispatchSvc GenerateCmdValue()
        {
            if (Owner == null)
                return new OpResultInDispatchSvc() { IsOK = false, Message = $"当前命令没有指定所属的JobWorker" };

            if (Owner.MyJob == null)
                return new OpResultInDispatchSvc() { IsOK = false, Message = $"当前命令所属Job为空" };

            //获取命令值
            var cmd = _nodeManager.GetNodeCmdAsync("13", WcsConsts.NodeType_LMOutPlace).GetAwaiter().GetResult();
            if (cmd == null)
                return new OpResultInDispatchSvc() { IsOK = false, Message = $"查询龙门的出库放货命令信息失败" };
            ushort cmdNo = (ushort)cmd.NodeCmdValue;

            //获取按电气定义的目标库位排、列、层，以及取档口
            bool ret = _jobCmdHelper.GetPlcCellXYZOfStockOutTask(
                Owner.MyJob.TaskId, out ushort column, out ushort face, out ushort usLayer, out ushort usSectNo,
                out ushort usColInSect, out int iSpecsValue, out ushort doorCode, out string failedReason);
            if (!ret)
                return new OpResultInDispatchSvc() { IsOK = false, Message = failedReason };

            //获取被当前调度任务占用的缓存位
            ret = _jobCmdHelper.GetCacheOccupiedByJob(Owner.MyJob, out CachePos, out failedReason);
            if (!ret)
                return new OpResultInDispatchSvc() { IsOK = false, Message = failedReason };

            //获取档案盒编号
            DispatchTask task = _taskManager.GetDispatchTaskByTaskIdAsync(Owner.MyJob.TaskId).Result;
            string palletCode = task.PlateCode; // 保留 WCS 中的原始档案盒编号。
            // 当前 PLC 不使用物料码；不能转换为 int 的编号下发 0，数字码沿用原有编码。
            // 后续传输完整字符串需配套调整 PLC 协议，此处暂时保留 4 字节字段。
            int.TryParse(palletCode, out int iPalletCode);

            mCmdValue = Db500GantryCommand.Transfer(cmdNo, Owner.MyJob.Id,
                column, face, usLayer, usSectNo, usColInSect, iSpecsValue, CachePos, doorCode, iPalletCode);

            return new OpResultInDispatchSvc() { IsOK = true, Message = null };
        }

        public OpResultInDispatchSvc SendCmdValue()
        {
            try
            {
                OpResultInDispatchSvc r = GenerateCmdValue();
                if (!r.IsOK)
                    return r;

                if (Owner == null)
                    return new OpResultInDispatchSvc() { IsOK = false, Message = $"当前命令没有指定所属的JobWorker" };

                if (Owner.MyJob == null)
                    return new OpResultInDispatchSvc() { IsOK = false, Message = $"当前命令所属Job为空" };

                //获取向PLC发送命令的变量地址
                DispatchJob job = Owner.MyJob;
                bool ret = _jobCmdHelper.GetPlcCmdTagAddrOfNode(job.NodeCode, out string plcName, out string tagName, out string failedReason);
                if (!ret)
                    return new OpResultInDispatchSvc() { IsOK = false, Message = failedReason };

                if (mCmdValue == null || mCmdValue.Length == 0)
                    return new OpResultInDispatchSvc() { IsOK = false, Message = "\"龙门出库放货\"命令值空" };

                string command = System.Text.Encoding.GetEncoding(28591).GetString(mCmdValue);

                ret = _plcHelper.WritePlcTag(plcName, tagName, command,
                    action: Owner.GenerateLog($"龙门出库放货（{nameof(LMOutPlaceCmd)}.{nameof(SendCmdValue)}）"));
                if (!ret)
                    return new OpResultInDispatchSvc() { IsOK = false, Message = $"PLC 点位 {plcName}.{tagName} 写入未获成功确认，详见 PLC 动作日志" };

                return new OpResultInDispatchSvc() { IsOK = true, Message = null };
            }
            catch (Exception ex)
            {
                return new OpResultInDispatchSvc() { IsOK = false, Message = ex.Message };
            }
        }

        public OpResultInDispatchSvc IsCmdFinished()
        {
            try
            {
                if (Owner == null)
                    return new OpResultInDispatchSvc() { IsOK = false, Message = $"当前命令没有指定所属的JobWorker" };

                if (Owner.MyJob == null)
                    return new OpResultInDispatchSvc() { IsOK = false, Message = $"当前命令所属Job为空" };


                DispatchJob job = Owner.MyJob;

                bool ret = _jobCmdHelper.GetPlcResponseTagAddrOfNode(job.NodeCode, out string plcName, out string respTagName, out string failedReason);
                if (!ret)
                    return new OpResultInDispatchSvc() { IsOK = false, Message = failedReason };

                PlcTagValue responseTagValue = _plcHelper.ReadPlcTag(plcName, respTagName);
                if (responseTagValue == null || responseTagValue.Quality == EnumQuality.Bad)
                    return new OpResultInDispatchSvc() { IsOK = false, Message = $"读取反馈变量{plcName}.{respTagName}失败" };

                byte[] response = System.Text.Encoding.GetEncoding(28591).GetBytes(responseTagValue.Value);
                if (response.Length != 12)
                    return new OpResultInDispatchSvc() { IsOK = false, Message = $"PLC反馈数据包含的字节数量错误，应为12个Byte，实际为{response.Length}个" };

                ushort cmdNo = (ushort)(response[0] << 8 | response[1]);
                ushort taskNo = (ushort)(response[2] << 8 | response[3]); //Job的ID
                ushort taskState = (ushort)(response[4] << 8 | response[5]);  //0：初始状态  1：正在执行  2：执行完成

                var cmd = _nodeManager.GetNodeCmdAsync("13", WcsConsts.NodeType_LMOutPlace).GetAwaiter().GetResult();
                if (cmd == null)
                    return new OpResultInDispatchSvc() { IsOK = false, Message = $"查询龙门出库放货命令信息失败" };
                ushort nodeCmdNo = (ushort)cmd.NodeCmdValue;

                if (cmdNo != nodeCmdNo || ((taskState is 1 or 2) && taskNo != job.Id))
                {
                    return new OpResultInDispatchSvc
                    {
                        IsOK = false,
                        Message = $"等待龙门出库放货回执。当前 {plcName}.{respTagName} 功能码={cmdNo}，PLC任务号={taskNo}，状态={taskState}。预期 功能码={nodeCmdNo}，PLC任务号={job.Id}，完成状态=2"
                    };
                }

                return taskState switch
                {
                    0 => new OpResultInDispatchSvc { IsOK = false, Message = $"PLC 尚未执行龙门出库放货，PLC任务号={job.Id}" },
                    1 => new OpResultInDispatchSvc { IsOK = false, Message = null },
                    2 => new OpResultInDispatchSvc
                    {
                        IsOK = true,
                        Message = $"龙门出库放货完成。{plcName}.{respTagName} 功能码={cmdNo}，PLC任务号={taskNo}，状态={taskState}，回执HEX={Convert.ToHexString(response)}"
                    },
                    _ => new OpResultInDispatchSvc { IsOK = false, Message = $"PLC 返回未知的任务执行状态 {taskState}，PLC任务号={taskNo}" }
                };
            }
            catch (Exception ex)
            {
                return new OpResultInDispatchSvc() { IsOK = false, Message = ex.Message };
            }
        }
    }
}
