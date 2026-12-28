using System;
using System.Buffers.Binary;

namespace Wcs.PlcTool;

/// <summary>DB500 的龙门命令。命令按 PLC UInt 的大端字节序发送，CRC 按当前接口约定留零。</summary>
public static class Db500GantryCommand
{
    /// <summary>柜门命令起始前的龙门命令长度，单位为字节。</summary>
    public const int FrameLength = 28;

    /// <summary>盘点起点和终点的节号偏移。位号位于对应节号之后的下一个 UInt。</summary>
    public const int StartSectionOffset = 10, EndSectionOffset = 20;

    /// <summary>出入库命令中条码的起始偏移，单位为字节。</summary>
    public const int BarcodeOffset = 22;

    /// <summary>出入库命令中柜门编号的起始偏移，单位为字节。</summary>
    public const int DoorOffset = 18;

    /// <summary>按 PLC 物理列和面取得 DB500 产品号。面号 1 为左、2 为右。</summary>
    public static int ProductNumberForRack(ushort column, ushort face)
    {
        // 第 1、2 列存放膜料，第 13 列以左右面划分两个粒料区。
        if (column <= 2)
            return 1;

        return column < 13 || (column == 13 && face == 1) ? 2 : 3;
    }

    /// <summary>生成回零或回避让位命令，未使用的字段填零。</summary>
    public static byte[] Motion(ushort function, int jobId) =>
        Pack(function, jobId, column: 0, face: 0, layer: 0, section: 0, position: 0, product: 0,
            field16: 0, field18: 0, field20: 0, field22: 0, field24: 0);

    /// <summary>生成手动回零命令，使用任务号 999，目标为第 1 列右面第 1 层第 1 节第 1 位，产品号为 1。</summary>
    public static byte[] ManualHome() =>
        Pack(function: 1, jobId: 999, column: 1, face: 2, layer: 1, section: 1, position: 1, product: 1,
            field16: 0, field18: 0, field20: 0, field22: 0, field24: 0);

    /// <summary>生成取放命令。面号 1 为左、2 为右；移库未使用的门锁和条码填零。</summary>
    public static byte[] Transfer(ushort function, int jobId, ushort column, ushort face,
        ushort layer, ushort section, ushort position, int product, int cache, ushort door = 0, int barcode = 0) =>
        Pack(function, jobId, column, face, layer, section, position, product, cache, door, 0,
            (ushort)(barcode >> 16), (ushort)barcode);

    /// <summary>生成功能码固定为 4 的同面同层盘库命令。起点传物理列、面，终点按接口传 PLC 排号。</summary>
    public static byte[] Inventory(int jobId, ushort column, ushort face,
        ushort layer, ushort startSection, ushort startPosition, int startProduct, ushort endRow,
        ushort endLayer, ushort endSection, ushort endPosition, int endProduct) =>
        Pack(function: 4, jobId, column, face, layer, startSection, startPosition, startProduct,
            endRow, endLayer, endSection, endPosition, endProduct);

    /// <summary>按 DB500 字段顺序写入 UInt，最后两个字节留作 CRC。</summary>
    private static byte[] Pack(ushort function, int jobId, ushort column, ushort face, ushort layer,
        ushort section, ushort position, int product, int field16, int field18, int field20, int field22, int field24)
    {
        var frame = new byte[FrameLength];
        int[] fields = { function, jobId, column, face, layer, section, position, product,
            field16, field18, field20, field22, field24 };
        for (int i = 0; i < fields.Length; i++)
            BinaryPrimitives.WriteUInt16BigEndian(frame.AsSpan(i * sizeof(ushort)), unchecked((ushort)fields[i]));
        return frame;
    }
}
