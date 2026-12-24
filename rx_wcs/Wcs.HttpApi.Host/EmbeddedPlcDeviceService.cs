using PlcServer.Devices.IDeviceServices;
using PlcServer.Devices.Models;
using Shared.Config;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace Wcs;

/// <summary>为 WCS 内嵌驱动合并项目标准点位，同时保留现场设备和额外点位配置。</summary>
internal sealed class EmbeddedPlcDeviceService : IDeviceService
{
    private readonly IDeviceService _source;
    private readonly IReadOnlyList<PlcNodeSetting> _nodes;

    public EmbeddedPlcDeviceService(IDeviceService source, IReadOnlyList<PlcNodeSetting> nodes)
    {
        _source = source;
        _nodes = nodes;
    }

    /// <summary>从 WCS 程序集读取与 PLCServer 共用的 DB500–DB502 点位清单。</summary>
    internal static IReadOnlyList<PlcNodeSetting> LoadNodes()
    {
        using var stream = typeof(EmbeddedPlcDeviceService).Assembly.GetManifestResourceStream("Wcs.EmbeddedPlcNodes.json")
            ?? throw new InvalidOperationException("缺少内嵌 PLCServer 点位清单。");
        var nodes = JsonSerializer.Deserialize<ConfigData>(stream)?.PlcNodeSettings;
        if (nodes == null || nodes.Count == 0)
            throw new InvalidOperationException("内嵌 PLCServer 点位清单为空。");
        return nodes;
    }

    /// <summary>从原配置来源读取现场设备及其连接参数。</summary>
    public List<PlcDevice> GetAllPlcDevices() => _source.GetAllPlcDevices();

    /// <summary>返回已有点位，并为现场已配置的设备应用标准点位。</summary>
    public List<PlcNode> GetAllPlcNodes()
    {
        var nodes = _source.GetAllPlcNodes();
        foreach (var device in GetAllPlcDevices())
            ApplyNodes(nodes, device.PlcName);
        return nodes;
    }

    /// <summary>返回指定 PLC 的实际驱动点位，设备名与现场配置一致。</summary>
    public List<PlcNode> GetAllPlcNodesInPlc(string plcName)
    {
        var nodes = _source.GetAllPlcNodesInPlc(plcName);
        ApplyNodes(nodes, plcName);
        return nodes;
    }

    /// <summary>按设备和点位名更新协议字段，保留既有点位的编号和备注，并补齐缺项。</summary>
    private void ApplyNodes(List<PlcNode> nodes, string plcName)
    {
        foreach (var definition in _nodes.Where(node => node.PlcName == plcName))
        {
            var node = nodes.SingleOrDefault(existing =>
                existing.PlcName == plcName && existing.NodeName == definition.NodeName);
            if (node == null)
            {
                node = new PlcNode { PlcName = plcName, NodeName = definition.NodeName };
                nodes.Add(node);
            }

            node.NodeAddr = definition.NodeAddr;
            node.NodeType = definition.NodeType;
            node.NodeAccess = definition.NodeAccess;
            node.IsPublish = definition.IsPublish;
        }
    }
}
