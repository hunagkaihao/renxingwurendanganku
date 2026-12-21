using System;
using System.Collections.Generic;
using System.Linq;
using Wcs.Dispatch;
using Wcs.Tasks.Models;

namespace Wcs.Tasks;

/// <summary>按已启动状态和优先级选择本轮可处理的调度任务。</summary>
public static class DispatchExecutionQueue
{
    /// <summary>WMS 与 WCS 约定的紧急优先级起始值，普通任务为 1。</summary>
    public const int UrgentPriority = 2;

    /// <summary>紧急订单或调度任务存在时，使用优先调度规则。</summary>
    public static bool UsesUrgentQueue(IEnumerable<DispatchTask> tasks, bool hasPendingUrgentOrder) =>
        hasPendingUrgentOrder || tasks.Any(task => task.Priority >= UrgentPriority);

    /// <summary>紧急任务等已启动或持有资源的任务结束，再单独执行队首的紧急任务。</summary>
    /// <param name="tasks">已载入的任务快照。</param>
    /// <param name="resourceOwners">本轮已经持有调度节点的任务 ID。</param>
    /// <param name="maxHandling">普通模式每轮可处理的最大任务数。</param>
    /// <param name="hasPendingUrgentOrder">是否还有已受理、尚未载入的紧急任务。</param>
    /// <returns>按本轮执行顺序排列的任务 ID。</returns>
    public static int[] Select(IEnumerable<DispatchTask> tasks, ISet<int> resourceOwners, int maxHandling, bool hasPendingUrgentOrder)
    {
        var ready = tasks.Where(task => task.State is EnumDispatchTaskState.WaitingDo or EnumDispatchTaskState.Doing)
            .OrderBy(task => task.Id).ToArray();
        if (maxHandling <= 0)
            return Array.Empty<int>();
        if (!UsesUrgentQueue(ready, hasPendingUrgentOrder))
            return ready.Take(maxHandling).Select(task => task.Id).ToArray();

        var active = ready.Where(task => task.State == EnumDispatchTaskState.Doing || resourceOwners.Contains(task.Id))
            .Select(task => task.Id).ToArray();
        if (active.Length > 0)
            return active;

        return ready.Where(task => task.Priority >= UrgentPriority)
            .OrderByDescending(task => task.Priority).ThenBy(task => task.Id)
            .Take(1).Select(task => task.Id).ToArray();
    }
}
