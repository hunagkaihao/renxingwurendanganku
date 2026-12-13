using System;
using System.Buffers.Binary;

namespace Wcs.PlcTool;

/// <summary>DB500 柜门命令。每个门对应 12 字节，字段按 PLC UInt 大端写入。</summary>
public static class Db500DoorCommand
{
    /// <summary>每个柜门槽的长度，单位为字节。</summary>
    public const int FrameLength = 12;

    /// <summary>写入开锁功能码和任务号，其余字段按协议留零。</summary>
    public static byte[] Open(ushort function, ushort jobId)
    {
        var frame = new byte[FrameLength];
        BinaryPrimitives.WriteUInt16BigEndian(frame, function);
        BinaryPrimitives.WriteUInt16BigEndian(frame.AsSpan(2), jobId);
        return frame;
    }
}
