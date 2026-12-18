using System;
using System.Collections.Generic;
using System.Text;
using Volo.Abp.Application.Dtos;
using WarehouseManagement.StockTasks;

namespace WarehouseManagement.TaskHiss.Dto
{
    public class TaskHisDto : AuditedEntityDto<int>
    {
        /// <summary>
        /// 任务类型
        /// </summary>
        public TaskType TaskTypeCode { get; set; }
        /// <summary>
        /// 料箱条码
        /// </summary>
        public string MaterialBarcode { get; set; }
        /// <summary>
        /// 关联的基础物料编码；无法确定关联时为空。
        /// </summary>
        public string MaterialCode { get; set; }
        /// <summary>任务发起人账号，智慧实验室直接发起时为“智慧实验室”；历史来源无法识别时为空。</summary>
        public string UserName { get; set; }
        /// <summary>
        /// 开始库位ID
        /// </summary>
        public int? StartCellId { get; set; }
        /// <summary>
        /// 开始库位编码
        /// </summary>
        public string StartCellPosition { get; set; }
        /// <summary>
        /// 结束库位ID
        /// </summary>
        public int? EndCellId { get; set; }
        /// <summary>
        /// 结束库位编码
        /// </summary>
        public string EndCellPosition { get; set; }
        /// <summary>
        /// 任务状态
        /// </summary>
        public TaskStatus TaskStatus { get; set; }
    }
}
