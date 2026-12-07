using System.Buffers.Binary;

namespace PlcServer.Jobs.Dtos
{
    public class LmCmdDto
    {
        public ushort CmdVal { get; set; } = 0;
        public ushort TaskId { get; set; } = 0;
        /// <summary>密集架物理列号。</summary>
        public ushort Column { get; set; }
        /// <summary>密集架面号，1 左、2 右。</summary>
        public ushort Face { get; set; }
        /// <summary>密集架层号。</summary>
        public ushort Layer { get; set; }
        /// <summary>密集架节号。</summary>
        public ushort Section { get; set; }
        /// <summary>密集架节内位号。</summary>
        public ushort Position { get; set; }
        /// <summary>取放库位或盘库起点的产品规格号。</summary>
        public ushort Product { get; set; }
        /// <summary>出入库缓存号，盘库时为终点排号。</summary>
        public ushort CacheOrEndRow { get; set; }
        /// <summary>出入库门锁号，盘库时为终点层号。</summary>
        public ushort DoorOrEndLayer { get; set; }
        /// <summary>出入库备用，盘库时为终点节号。</summary>
        public ushort ReservedOrEndSection { get; set; }
        /// <summary>出入库条码高位，盘库时为终点节内位号。</summary>
        public ushort BarcodeHighOrEndPosition { get; set; }
        /// <summary>出入库条码低位，盘库时为终点产品规格号。</summary>
        public ushort BarcodeLowOrEndProduct { get; set; }
        public ushort Crc { get; set; } = 0;

        /// <summary>DB500 龙门命令长度，单位为字节。</summary>
        public const int FrameLength = 28;

        /// <summary>解析调用方已校验长度的 DB500 大端 UInt 报文。</summary>
        internal static LmCmdDto Parse(byte[] frame)
        {
            // 西门子 UInt 按高字节在前排列。
            ushort Read(int offset) => BinaryPrimitives.ReadUInt16BigEndian(frame.AsSpan(offset));

            return new LmCmdDto
            {
                CmdVal = Read(0), TaskId = Read(2), Column = Read(4), Face = Read(6),
                Layer = Read(8), Section = Read(10), Position = Read(12), Product = Read(14),
                CacheOrEndRow = Read(16), DoorOrEndLayer = Read(18), ReservedOrEndSection = Read(20),
                BarcodeHighOrEndPosition = Read(22), BarcodeLowOrEndProduct = Read(24), Crc = Read(26)
            };
        }
    }
}
