using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace WarehouseManagement.Cells.Dto
{
    public class CellInitDto
    {
        /// <summary>纳入初始化的最大物理列号。</summary>
        public ushort Column { get; set; }
        /// <summary>最大面号，1 为左面，2 包括左、右两面。</summary>
        public ushort Face { get; set; }
        /// <summary>纳入初始化的最大层号。</summary>
        public ushort Layer { get; set; }
        /// <summary>纳入初始化的最大节号。</summary>
        public ushort Section { get; set; }
        /// <summary>纳入初始化的最大位号。</summary>
        public ushort Position { get; set; }

    }
}
