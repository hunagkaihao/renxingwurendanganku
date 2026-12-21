using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations.Schema;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Volo.Abp.Domain.Entities.Auditing;
using Volo.Abp.MultiTenancy;
using Volo.Abp.Data;

namespace WarehouseManagement.Checks.Aggregates
{
    public class Check : FullAuditedAggregateRoot<int>, IMultiTenant
    {
        /// <summary>
        /// 出入库记录表
        /// </summary>
        private Check()
        {
            Details = new List<CheckDetail>();
        }
        public Check(string areaCode)
        {
            //CheckCode = checkCode;
            CheckCode = "C" + DateTime.Now.ToString("yyyyMMddHHmmss");
            AreaCode = areaCode;
            CheckType = CheckType.AreaCodeAuto;
            CheckStatus = CheckStatus.Waiting;
            CreateTime = DateTime.Now.ToString();
            Details = new List<CheckDetail>();
        }
        /// <summary>
        /// 盘点编号
        /// </summary>
        public string CheckCode { get; set; }
        /// <summary>
        /// 盘点类型
        /// </summary>
        public CheckType CheckType { get; set; }
        /// <summary>
        /// 物料码
        /// </summary>
        public string MaterialCode { get; set; }
        /// <summary>
        /// 物料批次
        /// </summary>
        public string BatchNo { get; set; }
        /// <summary>
        /// 区域编码
        /// </summary>
        public string AreaCode { get; set; }
        /// <summary>
        /// 供应商
        /// </summary>
        public string Supplier { get; set; }
        /// <summary>
        /// 创建时间
        /// </summary>
        public string CreateTime { get; set; }
        /// <summary>
        /// 盘点执行状态
        /// </summary>
        public CheckStatus CheckStatus { get; set; }
        /// <summary>
        /// 开始时间
        /// </summary>
        public string BeginTime { get; set; }
        /// <summary>
        /// 结束时间
        /// </summary>
        public string FinishTime { get; set; }
        /// <summary>
        /// 审核时间
        /// </summary>
        public string VerifyFinishTime { get; set; }
        /// <summary>
        /// 准确性标识
        /// </summary>
        public int AccuracyFlag { get; set; }
        /// <summary>开始逐库位盘点时的停止代次。空值表示升级前已下发扫描范围的计划。</summary>
        [NotMapped]
        public string StopGeneration
        {
            get => this.GetProperty<string>(nameof(StopGeneration));
            set => this.SetProperty(nameof(StopGeneration), value);
        }
        /// <summary>
        /// 盘点计划明细
        /// </summary>
        public List<CheckDetail> Details { get; private set; }
        /// <summary>
        /// 租赁id
        /// </summary>
        public Guid? TenantId { get; set; }

        public void AddDetail(int CheckDetailId)
        {
            if (Details.Any(e => e.Id == CheckDetailId))
            {
                //throw new DataDictionaryDomainException(message: "数据字典项已存在");
            }
            Details.Add(new CheckDetail(Id));
        }

        public void RemoveDetail(int CheckDetailId)
        {
            var detail = Details.FirstOrDefault(item => item.Id == CheckDetailId);
            if (null == detail)
            {
                //throw new DataDictionaryDomainException(message: "数据字典项不存在");
            }

            Details.Remove(detail);
        }

    }
}
