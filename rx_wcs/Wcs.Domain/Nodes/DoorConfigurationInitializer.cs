using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Volo.Abp.DependencyInjection;
using Volo.Abp.Domain.Repositories;
using Volo.Abp.Uow;
using Wcs.ConfigTool;
using Wcs.Dispatch;
using Wcs.Nodes.Models;
using Wcs.Processes.Models;
using Wcs.Processes.ProcessTemplates;
using Wcs.Tasks.Models;

namespace Wcs.Nodes;

/// <summary>补齐配置门及缺失流程，修正历史重名标签和旧版标准出库流程。</summary>
public class DoorConfigurationInitializer : ITransientDependency
{
    private readonly DoorConfiguration _doors;
    private readonly IRepository<DispatchNode, int> _nodes;
    private readonly IRepository<DispatchProcess, int> _processes;
    private readonly IRepository<DispatchProcessStep, int> _steps;
    private readonly IRepository<DispatchProcessStepPrecondition, int> _conditions;
    private readonly IRepository<DispatchProcessStepResource, int> _resources;
    private readonly IUnitOfWorkManager _uow;
    private readonly IRepository<DispatchTask, int> _tasks;
    private readonly ILogger<DoorConfigurationInitializer> _logger;

    public DoorConfigurationInitializer(DoorConfiguration doors, IRepository<DispatchNode, int> nodes,
        IRepository<DispatchProcess, int> processes, IRepository<DispatchProcessStep, int> steps,
        IRepository<DispatchProcessStepPrecondition, int> conditions,
        IRepository<DispatchProcessStepResource, int> resources, IUnitOfWorkManager uow,
        IRepository<DispatchTask, int> tasks, ILogger<DoorConfigurationInitializer> logger)
    {
        _doors = doors; _nodes = nodes; _processes = processes; _steps = steps;
        _conditions = conditions; _resources = resources; _uow = uow;
        _tasks = tasks; _logger = logger;
    }

    public async Task EnsureAsync()
    {
        using var unit = _uow.Begin(requiresNew: true, isTransactional: true);
        var nodes = await _nodes.GetListAsync();
        var processes = await _processes.GetListAsync();
        var steps = await _steps.GetListAsync();
        var conditions = await _conditions.GetListAsync();
        var resources = await _resources.GetListAsync();
        int nextNodeId = Math.Max(1000, nodes.Select(n => n.Id).DefaultIfEmpty(0).Max() + 1);
        int nextProcessId = processes.Select(p => p.Id).DefaultIfEmpty(0).Max() + 1;
        int nextStepId = steps.Select(s => s.Id).DefaultIfEmpty(0).Max() + 1;
        int firstNewProcessId = nextProcessId;

        foreach (string code in _doors.Codes)
        {
            var node = nodes.SingleOrDefault(n => n.NodeCode == code);
            if (node != null && node.NodeTypeCode != "12")
                throw new InvalidOperationException($"柜门配置 {code} 与现有非柜门节点冲突。");
            if (node == null)
            {
                node = new DispatchNode(nextNodeId++)
                {
                    NodeCode = code, NodeName = $"取档口{DoorConfiguration.Number(code)}", NodeTypeCode = "12",
                    DASpecs = DoorConfiguration.DefaultSpecs(code),
                    CmdTagName = $"Plc1.{DoorConfiguration.CommandTag(code)}",
                    ResponseTagName = $"Plc1.{DoorConfiguration.ResponseTag(code)}",
                    TaskIdOwnIt = -1, NodeState = EnumDispatchNodeState.Idle
                };
                await _nodes.InsertAsync(node);
                nodes.Add(node);
            }

            // 旧版本将 11、12 组相同尾号映射为同一标签；只修正膜料门的旧默认值，保留现场自定义配置。
            if (code.StartsWith("11", StringComparison.Ordinal))
            {
                string oldCommand = $"Plc1.Door{DoorConfiguration.Number(code)}_Cmd";
                string oldResponse = $"Plc1.Door{DoorConfiguration.Number(code)}_Response";
                if (node.CmdTagName == oldCommand || node.ResponseTagName == oldResponse)
                {
                    if (node.NodeState != EnumDispatchNodeState.Idle)
                        throw new InvalidOperationException($"柜门 {code} 正在使用历史重复标签，请先处理活动任务再重启。");
                    if (node.CmdTagName == oldCommand) node.CmdTagName = $"Plc1.{DoorConfiguration.CommandTag(code)}";
                    if (node.ResponseTagName == oldResponse) node.ResponseTagName = $"Plc1.{DoorConfiguration.ResponseTag(code)}";
                    await _nodes.UpdateAsync(node);
                    var processIds = processes.Where(p => p.StartNodeCode == code || p.EndNodeCode == code)
                        .Select(p => p.Id).ToHashSet();
                    foreach (var condition in conditions.Where(c => processIds.Contains(c.ProcessId)))
                    {
                        if (condition.ConditionName != oldCommand && condition.ConditionName != oldResponse) continue;
                        condition.ConditionName = condition.ConditionName == oldCommand ? node.CmdTagName : node.ResponseTagName;
                        await _conditions.UpdateAsync(condition);
                    }
                }
            }

            // 空库首次部署仍沿用已有基础数据初始化流程；基础节点就绪后才补柜门过程。
            if (!new[] { "13001", "15001", "18001" }.All(c => nodes.Any(n => n.NodeCode == c))) continue;
            foreach (bool inbound in new[] { true, false })
            {
                string start = inbound ? code : "15001", end = inbound ? "15001" : code;
                if (processes.Any(p => p.StartNodeCode == start && p.EndNodeCode == end)) continue;

                // 优先复用同规格柜门的已配置业务过程，包括现场增加的开门授权工步。
                var peer = processes.Where(p => inbound ? p.EndNodeCode == "15001" : p.StartNodeCode == "15001")
                    .Where(p => _doors.Contains(inbound ? p.StartNodeCode : p.EndNodeCode))
                    .OrderByDescending(p => nodes.Any(n => n.NodeCode == (inbound ? p.StartNodeCode : p.EndNodeCode) && n.DASpecs == node.DASpecs))
                    .ThenBy(p => p.Id).FirstOrDefault();
                int processId = nextProcessId++;
                List<DispatchProcessStep> sourceSteps;
                List<DispatchProcessStepPrecondition> sourceConditions;
                List<DispatchProcessStepResource> sourceResources;
                string peerDoor = peer == null ? code : inbound ? peer.StartNodeCode : peer.EndNodeCode;
                if (peer != null)
                {
                    sourceSteps = steps.Where(s => s.ProcessId == peer.Id).ToList();
                    sourceConditions = conditions.Where(c => c.ProcessId == peer.Id).ToList();
                    sourceResources = resources.Where(r => r.ProcessId == peer.Id).ToList();
                    if (sourceSteps.Count == 0)
                        throw new InvalidOperationException($"参考柜门流程 {peer.Id} 没有工步，不能为 {code} 自动复制。");
                }
                else
                {
                    BaseTemplate template = inbound ? new RK_FixMJJ_Cache() : new CK_FixMJJ_Cache();
                    template.ProcessId = processId; template.StartNode = start; template.EndNode = end;
                    template.Build();
                    sourceSteps = template.Details; sourceConditions = template.Preconditions; sourceResources = template.Resources;
                }
                string Remap(string value) => value?.Replace(DoorConfiguration.CommandTag(peerDoor), DoorConfiguration.CommandTag(code))
                    .Replace(DoorConfiguration.ResponseTag(peerDoor), DoorConfiguration.ResponseTag(code))
                    .Replace(peerDoor, code);
                var process = new DispatchProcess(processId, start, end);
                await _processes.InsertAsync(process); processes.Add(process);
                foreach (var s in sourceSteps)
                {
                    var copy = new DispatchProcessStep(nextStepId++)
                    {
                        ProcessId = processId, Sequence = s.Sequence, NodeCode = Remap(s.NodeCode),
                        JobWorkerId = s.JobWorkerId, JobCmdId = s.JobCmdId,
                        NextTrueStep = s.NextTrueStep, NextFalseStep = s.NextFalseStep, Describe = s.Describe
                    };
                    await _steps.InsertAsync(copy); steps.Add(copy);
                }
                foreach (var c in sourceConditions)
                {
                    var copy = new DispatchProcessStepPrecondition
                    {
                        ProcessId = processId, Sequence = c.Sequence, ConditionName = Remap(c.ConditionName),
                        ConditionValue = c.ConditionValue, Describe = c.Describe
                    };
                    await _conditions.InsertAsync(copy); conditions.Add(copy);
                }
                foreach (var r in sourceResources)
                {
                    var copy = new DispatchProcessStepResource { ProcessId = processId, Sequence = r.Sequence, Resource = Remap(r.Resource) };
                    await _resources.InsertAsync(copy); resources.Add(copy);
                }
            }
        }
        // 同一事务内先保存新复制的流程，避免升级时把待插入的工步标记为更新。
        if (nextProcessId != firstNewProcessId) await unit.SaveChangesAsync();

        var activeTasks = await _tasks.GetListAsync(task => task.State == EnumDispatchTaskState.Created ||
            task.State == EnumDispatchTaskState.ToJobs || task.State == EnumDispatchTaskState.WaitingDo ||
            task.State == EnumDispatchTaskState.Doing);
        var activeProcessIds = activeTasks.Select(task => task.ProcessId).ToHashSet();
        foreach (var process in processes.Where(p => p.StartNodeCode == "15001" && _doors.Contains(p.EndNodeCode)))
        {
            var processSteps = steps.Where(step => step.ProcessId == process.Id).OrderBy(step => step.Sequence).ToList();
            await UpdateStandardOutboundFlowAsync(process, processSteps, conditions, resources, activeProcessIds);
        }
        await unit.CompleteAsync();
    }

    /// <summary>将开门移到放货之后，并保留放货时占用的龙门资源直到完成回零判断。</summary>
    private async Task UpdateStandardOutboundFlowAsync(DispatchProcess process, List<DispatchProcessStep> steps,
        List<DispatchProcessStepPrecondition> conditions, List<DispatchProcessStepResource> resources, HashSet<int> activeProcessIds)
    {
        var legacyPath = new[] { (1, 9, 2, 0), (2, 10, 3, 0), (3, 16, 4, 5), (4, 2, 5, 0), (5, 1, 0, 0) };
        var openFirstPath = new[] { (1, 9, 2, 0), (2, 10, 3, 0), (3, 1, 4, 0), (4, 16, 5, 0), (5, 2, 0, 0) };
        var path = steps.Select(step => (step.Sequence, step.JobCmdId, step.NextTrueStep, step.NextFalseStep));
        bool needsReorder = path.SequenceEqual(legacyPath) && steps[4].NodeCode == process.EndNodeCode;
        if (!needsReorder && (!path.SequenceEqual(openFirstPath) || steps[2].NodeCode != process.EndNodeCode)) return;

        int openStep = needsReorder ? 5 : 3;
        var openResources = resources.Where(r => r.ProcessId == process.Id && r.Sequence == openStep).ToList();
        bool needsResourceUpdate = openResources.Count == 1 && openResources[0].Resource == process.EndNodeCode;
        if (!needsReorder && !needsResourceUpdate) return;
        if (activeProcessIds.Contains(process.Id))
        {
            // 任务的 Jobs 保存旧工步顺序，执行时仍按流程读取对应资源和条件。
            _logger.LogWarning("出库流程 {ProcessId}（柜门 {DoorCode}）仍有活动任务，任务结束后重启 WCS 更新开门工步配置",
                process.Id, process.EndNodeCode);
            return;
        }

        if (needsResourceUpdate)
        {
            openResources[0].Resource = $"13001,{process.EndNodeCode}";
            if (!needsReorder) await _resources.UpdateAsync(openResources[0]);
        }
        if (!needsReorder) return;

        steps[2].Sequence = 4;
        steps[2].NextTrueStep = 5;
        steps[2].NextFalseStep = 0;
        steps[3].Sequence = 5;
        steps[3].NextTrueStep = 0;
        steps[4].Sequence = 3;
        steps[4].NextTrueStep = 4;
        foreach (var step in steps.Skip(2)) await _steps.UpdateAsync(step);

        foreach (var condition in conditions.Where(c => c.ProcessId == process.Id && c.Sequence is >= 3 and <= 5))
        {
            condition.Sequence = condition.Sequence == 5 ? 3 : condition.Sequence + 1;
            await _conditions.UpdateAsync(condition);
        }
        foreach (var resource in resources.Where(r => r.ProcessId == process.Id && r.Sequence is >= 3 and <= 5))
        {
            resource.Sequence = resource.Sequence == 5 ? 3 : resource.Sequence + 1;
            await _resources.UpdateAsync(resource);
        }
    }
}
