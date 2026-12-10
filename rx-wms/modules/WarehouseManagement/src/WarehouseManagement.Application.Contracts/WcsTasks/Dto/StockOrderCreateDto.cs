using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Newtonsoft.Json;

namespace WarehouseManagement.WcsTasks.Dto
{
    public class StockOrderCreateDto
    {
        public StockOrderCreateDto(string orderCode, string plateCode, string startNode, string endNode,
            string taskType, int priority, int? productType = null)
        {
            OrderCode = orderCode;
            PlateCode = plateCode;
            StartNode = startNode;
            EndNode = endNode;
            TaskType = taskType;
            Priority = priority;
            ProductType = productType;
        }
        public StockOrderCreateDto(){

        }
        /// <summary>
        /// 订单编号，唯一值
        /// </summary>
        [JsonProperty("orderCode")]
        public string OrderCode { get; set; }
        /// <summary>
        /// 档案盒编号
        /// </summary>
        [JsonProperty("plateCode")]
        public string PlateCode { get; set; }
        /// <summary>
        /// 起点设备码或库位码；物理库位依次为列、面、层、节、位，兼容三段库位码。
        /// </summary>
        [JsonProperty("startNode")]
        public string StartNode { get; set; }
        /// <summary>
        /// 终点设备码或库位码；物理库位依次为列、面、层、节、位，兼容三段库位码。
        /// </summary>
        [JsonProperty("endNode")]
        public string EndNode { get; set; }
        /// <summary>
        /// WMS 传给 WCS 的任务类型。当前 WCS 接收但仍按起点和终点推导实际类型。
        /// </summary>
        [JsonProperty("taskType")]
        public string TaskType { get; set; }
        /// <summary>
        /// 执行优先级，值越大，优先级越高
        /// </summary>
        [JsonProperty("priority")]
        public int Priority { get; set; }

        /// <summary>PLC 产品号。膜料为 1，粒料按列面分区为 2 或 3；缺省时由 WCS 推导。</summary>
        [JsonProperty("productType", NullValueHandling = NullValueHandling.Ignore)]
        public int? ProductType { get; set; }
    }
}
