using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace WarehouseManagement.Cells;

/// <summary>WMS 与 WCS 共用的实体窗口编码，门号后三位等于 PLC 数组下标。</summary>
public static class WcsDoorLayout
{
    /// <summary>按正面从上到下、每排从左到右排列的 22 个实体门号。</summary>
    public static IReadOnlyList<string> Codes { get; } = Array.AsReadOnly(Enumerable.Range(12001, 22)
        .Select(code => code.ToString(CultureInfo.InvariantCulture)).ToArray());

    /// <summary>检查编码是否精确对应一个实体窗口。测试门和旧别名不参与现场调度。</summary>
    public static bool Contains(string code) => Codes.Contains(code, StringComparer.Ordinal);
}
