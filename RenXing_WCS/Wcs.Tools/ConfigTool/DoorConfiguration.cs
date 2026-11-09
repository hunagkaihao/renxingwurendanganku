using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;
using Volo.Abp.DependencyInjection;

namespace Wcs.ConfigTool;

/// <summary>柜门清单是唯一启用来源；11 为膜料盒、12 为样品瓶，两组使用独立 PLC 标签。</summary>
public sealed class DoorConfiguration : ISingletonDependency
{
    private readonly HashSet<string> _codes;
    public IReadOnlyList<string> Codes { get; }

    public DoorConfiguration(IOptions<ConfigOptions> options)
    {
        var codes = options.Value.DoorCodes ?? throw new ArgumentException("Wcs:DoorCodes 必须是柜门编号列表。");
        _codes = new HashSet<string>(StringComparer.Ordinal);
        foreach (string code in codes)
        {
            if (!IsDoorCode(code))
                throw new ArgumentException($"柜门编号 {code} 无效，应为 11001～11999 或 12001～12999。");
            if (!_codes.Add(code))
                throw new ArgumentException($"Wcs:DoorCodes 中柜门编号 {code} 重复。");
        }
        Codes = codes.OrderBy(c => c, StringComparer.Ordinal).ToArray();
    }

    public static bool IsDoorCode(string code) => code != null &&
        Regex.IsMatch(code, @"\A1[12][0-9]{3}\z") && code.Substring(2) != "000";
    public bool Contains(string code) => code != null && _codes.Contains(code);
    public void ValidateEndpoint(string code)
    {
        if (IsDoorCode(code) && !Contains(code))
            throw new ArgumentException($"柜门 {code} 未在 Wcs:DoorCodes 中启用。");
    }
    public string RequireDoor(string code)
    {
        if (!Contains(code)) throw new ArgumentException($"柜门 {code} 未在 Wcs:DoorCodes 中启用。");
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
