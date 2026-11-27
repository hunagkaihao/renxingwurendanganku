using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;
using Volo.Abp.DependencyInjection;

namespace Wcs.ConfigTool;

/// <summary>按柜门清单和 PLC 运行模式确定启用门；11 组仅用于本地模拟。</summary>
public sealed class DoorConfiguration : ISingletonDependency
{
    private readonly HashSet<string> _codes;
    public IReadOnlyList<string> Codes { get; }

    public DoorConfiguration(IOptions<ConfigOptions> options)
    {
        var codes = options.Value.DoorCodes ?? throw new ArgumentException("Wcs:DoorCodes 必须是柜门编号列表。");
        var configured = new HashSet<string>(StringComparer.Ordinal);
        foreach (string code in codes)
        {
            if (!IsDoorCode(code))
                throw new ArgumentException($"柜门编号 {code} 无效，应为 11001～11999 或 12001～12999。");
            if (!configured.Add(code))
                throw new ArgumentException($"Wcs:DoorCodes 中柜门编号 {code} 重复。");
        }
        _codes = options.Value.PlcSimulation ? configured : configured.Where(code => !IsSimulationOnly(code)).ToHashSet(StringComparer.Ordinal);
        Codes = _codes.OrderBy(c => c, StringComparer.Ordinal).ToArray();
    }

    public static bool IsDoorCode(string code) => code != null &&
        Regex.IsMatch(code, @"\A1[12][0-9]{3}\z") && code.Substring(2) != "000";
    /// <summary>识别仅在本地 PLC 模拟中使用的膜料门编号。</summary>
    public static bool IsSimulationOnly(string code) => IsDoorCode(code) && code.StartsWith("11", StringComparison.Ordinal);
    public bool Contains(string code) => code != null && _codes.Contains(code);
    public void ValidateEndpoint(string code)
    {
        if (IsDoorCode(code) && !Contains(code))
            RequireDoor(code);
    }
    public string RequireDoor(string code)
    {
        if (!Contains(code)) throw new ArgumentException($"柜门 {code} 在当前 PLC 模式下未启用。");
        return code;
    }
    public static int Number(string code) => IsDoorCode(code)
        ? int.Parse(code.Substring(2)) : throw new ArgumentException($"无效柜门编号 {code}");
    /// <summary>PLC 标签使用的柜门标识：12 组兼容历史门号，11 组使用完整编码，避免跨组重名。</summary>
    private static string TagIdentifier(string code)
    {
        var number = Number(code); // 统一校验编码；Number 仍表示组内门号，不改变协议门号。
        return code.StartsWith("11", StringComparison.Ordinal) ? code : number.ToString();
    }
    /// <summary>柜门命令标签，膜料盒示例 Door11001_Cmd，样品瓶沿用 Door1_Cmd。</summary>
    public static string CommandTag(string code) => $"Door{TagIdentifier(code)}_Cmd";
    /// <summary>与命令标签配对的柜门反馈标签。</summary>
    public static string ResponseTag(string code) => $"Door{TagIdentifier(code)}_Response";
    // 保持原 1～8 号门规格；新增门沿用原 4～8 号门的默认 _1cm，已存在节点不覆盖。
    public static string DefaultSpecs(string code) => Number(code) switch
    { 1 => "_5cm", 2 => "_3cm", 3 => "_2cm", _ => "_1cm" };
}
