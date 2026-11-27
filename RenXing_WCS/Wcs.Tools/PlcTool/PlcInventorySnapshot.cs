using System;
using System.Buffers.Binary;
using System.Text;

namespace Wcs.PlcTool;

/// <summary>DB501 字节 8–16 的盘点快照，包含单库位计数、节列、DInt 条码和任务完成计数。</summary>
public readonly record struct PlcInventorySnapshot(byte CellCounter, byte Section, byte Column, int Barcode, byte TaskCounter)
{
    /// <summary>PLCServer 发布整段盘点数据的标签名。</summary>
    public const string TagName = "InventorySnapshot";

    /// <summary>解析质量良好的 9 字节快照，条码按 Siemens 大端有符号整数读取。</summary>
    public static bool TryParse(PlcTagValue value, out PlcInventorySnapshot snapshot)
    {
        snapshot = default;
        if (value?.Quality != EnumQuality.Good || value.Value?.Length != 9)
            return false;

        byte[] bytes = Encoding.Latin1.GetBytes(value.Value);
        snapshot = new(bytes[0], bytes[1], bytes[2], BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(4, 4)), bytes[8]);
        return true;
    }

    /// <summary>计算 Byte 计数增量，255 后的 0 也是一次有效递增。</summary>
    public static int CounterDelta(byte previous, byte current) => (current - previous + 256) % 256;
}
