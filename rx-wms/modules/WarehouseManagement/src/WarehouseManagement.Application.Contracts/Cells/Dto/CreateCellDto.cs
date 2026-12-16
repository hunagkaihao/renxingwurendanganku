using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Text;

namespace WarehouseManagement.Cells.Dto
{
    public class CreateCellDto
    {
        private const string CellRegex = @"^[1-9]\d*-[1-9]\d*-[1-9]\d*$";
        [Required]
        //[RegularExpression(CellRegex)]//库位编码验证
        /// <summary>货架使用列-面-层-节-位。历史三段库位下发时需要物理地址映射。</summary>
        public string CellCode { get; set; }
        public string CellType { get; set; }
        public string CellName { get; set; }
        public string CellModel { get; set; }
        public int WarehouseId { get; set; }

    }
}
