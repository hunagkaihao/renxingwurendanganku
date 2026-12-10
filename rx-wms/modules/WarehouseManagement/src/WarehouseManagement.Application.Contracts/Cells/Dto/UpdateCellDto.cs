using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Text;

namespace WarehouseManagement.Cells.Dto
{
    public class UpdateCellDto
    {
        [Required]
        public int Id { get; set; }
        /// <summary>货架可按已确认的映射升级为列-面-层-节-位的五段码，库位名称随编码更新。</summary>
        public string CellCode { get; set; }
        public string CellType { get; set; }
        public string CellName { get; set; }
        public string CellModel { get; set; }
        public int WarehouseId { get; set; }
    }
}
