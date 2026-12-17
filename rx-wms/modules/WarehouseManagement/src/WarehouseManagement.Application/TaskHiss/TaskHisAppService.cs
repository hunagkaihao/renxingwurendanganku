using WarehouseManagement.TaskHiss.Dto;
using WarehouseManagement.Permissions;
using Lion.AbpPro.Extension.Customs.Dtos;
using Microsoft.AspNetCore.Authorization;
using System;
using System.Collections.Generic;
using System.Text;
using System.Threading.Tasks;
using Volo.Abp;
using Volo.Abp.Application.Dtos;
using Volo.Abp.Data;
using Volo.Abp.Domain.Repositories;
using WarehouseManagement.TaskHiss.Aggregates;
using Lion.AbpPro.Extension.System;
using System.Linq;
using WarehouseManagement.Goodss;
using WarehouseManagement.Cells;
using WarehouseManagement.StockTasks;
using WarehouseManagement.Material;
using WarehouseManagement.MaterialBoxs;
using WarehouseManagement.MaterialBoxs.Aggregates;
using TaskStatus = WarehouseManagement.StockTasks.TaskStatus;

namespace WarehouseManagement.TaskHiss
{
    //[Authorize(WarehouseManagementPermissions.TaskHisManagement.Default)]
    public class TaskHisAppService : WarehouseManagementAppService,
         ITaskHisAppService //implement the ITaskHisAppService
    {
        //private readonly IRepository<TaskHis, Guid> _taskHisRepository;
        /// <summary>
        ///  注意 为了快速直接注入仓库层 规范上是不允许的
        ///  这里注入仓储也只是为了查询分页
        ///  如果是其他的操作全部通过对应manger进行操作
        /// </summary>
        private readonly ITaskHisRepository _taskHisRepository;
        private readonly TaskHisManager _taskHisManagement;
        private readonly ITaskHisDetailRepository _taskHisDetailRepository;
        private readonly IGoodsRepository _goodsRepository;
        private readonly IStockTaskRepository _stockTaskRepository;
        private readonly ICellRepository _cellRepository;
        private readonly IMaterialRepository _archiveRepository;
        private readonly IMaterialBoxRepository _materialBoxRepository;
        private readonly IDataFilter _dataFilter;
        public TaskHisAppService(ITaskHisRepository taskHisRepository, TaskHisManager taskHisManagement,
            ITaskHisDetailRepository taskHisDetailRepository, IGoodsRepository goodsRepository,
            IStockTaskRepository stockTaskRepository, ICellRepository cellRepository, IMaterialRepository archiveRepository,
            IMaterialBoxRepository materialBoxRepository, IDataFilter dataFilter)
        {
            _taskHisRepository = taskHisRepository;
            _taskHisManagement = taskHisManagement;
            _taskHisDetailRepository = taskHisDetailRepository;
            _goodsRepository = goodsRepository;
            _stockTaskRepository = stockTaskRepository;
            _cellRepository = cellRepository;
            _archiveRepository = archiveRepository;
            _materialBoxRepository = materialBoxRepository;
            _dataFilter = dataFilter;
        }
        //[Authorize(WarehouseManagementPermissions.TaskHisManagement.Create)]
        //public async Task<TaskHisDto> CreateAsync(CreateTaskHisDto input)
        //{
        //    var stockTaskObj = await _stockTaskRepository.FindByIdAsync(input.StockTaskId);
        //    var taskHis = await _taskHisManagement.CreateAsync(stockTaskObj, stockTaskObj.Details);
        //    return  base.ObjectMapper.Map<TaskHis, TaskHisDto>(taskHis);
        //}
       
        /// <summary>
        /// 获取页列表
        /// </summary>
        /// <param name="input"></param>
        /// <returns></returns>
        public async Task<PagedResultDto<TaskHisDto>> GetPagingListAsync(PagingTaskHisListInput input)
        {
            // 获取任务历史表
            var queryable = await _taskHisRepository.GetQueryableAsync();

            // 查询符合条件的数据
            var query = from taskHis in queryable
                        where taskHis.CreationTime >= input.StartCreationTime & 
                              taskHis.CreationTime <= input.EndCreationTime  & 
                              taskHis.MaterialBarcode.Contains(input.Filter.IsNullOrEmpty() ? "" : input.Filter.Trim()) & 
                              (input.TaskStatus == "All" ? 1 == 1 : taskHis.TaskStatus == Enum.Parse<TaskStatus>(input.TaskStatus))
                              orderby taskHis.CreationTime descending
                              select new { taskHis};

            // 降序排序
            query = query
                    .OrderByDescending(f => f.taskHis.Id)
                    .Skip(input.SkipCount)
                    .Take(input.PageSize);

            var materialBoxQueryable = await _materialBoxRepository.GetQueryableAsync();
            var materialQueryable = await _archiveRepository.GetQueryableAsync();
            // 分页后关联基础物料编码，保留无法关联物料的历史记录。
            var queryResult = await AsyncExecuter.ToListAsync(query.Select(x => new
            {
                x.taskHis,
                materialCode = (from box in materialBoxQueryable
                                from detail in box.Details
                                join material in materialQueryable on detail.MaterialId equals material.Id
                                where box.MaterialBoxBarcode == x.taskHis.MaterialBarcode && !detail.IsDeleted
                                orderby box.Id, detail.Id
                                select material.MaterialCode).FirstOrDefault()
                    // 兼容旧记录直接使用基础编码作条码的情况，不截取条码猜测编码。
                    ?? materialQueryable.Where(material => material.MaterialCode == x.taskHis.MaterialBarcode)
                        .Select(material => material.MaterialCode).FirstOrDefault()
            }));

            var smartLabCodes = await GetSmartLabCodesByHistoryIdAsync(queryResult.Select(x => x.taskHis).ToList());
            var taskHisDtos = queryResult.Select(x =>
            {
                var taskHisDtos = ObjectMapper.Map<TaskHis, TaskHisDto>(x.taskHis);
                taskHisDtos.MaterialCode = smartLabCodes.GetValueOrDefault(x.taskHis.Id) ?? x.materialCode;
                return taskHisDtos;
            }).ToList();

            // 统计总数
            var totalCount = queryResult.Count()+ input.SkipCount;

            return new PagedResultDto<TaskHisDto>(totalCount, taskHisDtos);
        }

        /// <summary>按历史记录 ID 读取智慧实验室编码，优先用归档值，再查原任务和实物。</summary>
        private async Task<Dictionary<int, string>> GetSmartLabCodesByHistoryIdAsync(IReadOnlyCollection<TaskHis> histories)
        {
            var historicalTasks = histories.Where(history => string.IsNullOrWhiteSpace(history.SampleMaterialCode)).ToList();
            var taskIds = historicalTasks.Select(task => task.StockTaskId).Where(id => id > 0).Distinct().ToList();
            var codeByTaskId = new Dictionary<int, string>();
            if (taskIds.Count > 0)
            {
                using var includeArchived = _dataFilter.Disable<ISoftDelete>();
                var stockTasks = await _stockTaskRepository.GetListAsync(task => taskIds.Contains(task.Id));
                codeByTaskId = stockTasks.Where(task => !string.IsNullOrWhiteSpace(task.SampleMaterialCode))
                    .ToDictionary(task => task.Id, task => task.SampleMaterialCode);
            }

            var barcodes = historicalTasks.Where(task => !codeByTaskId.ContainsKey(task.StockTaskId))
                .Select(task => task.MaterialBarcode).Where(barcode => !string.IsNullOrEmpty(barcode)).Distinct().ToList();
            var boxes = barcodes.Count == 0 ? new List<MaterialBox>()
                : await _materialBoxRepository.GetListAsync(box => barcodes.Contains(box.MaterialBoxBarcode));
            var codeByBarcode = boxes.Where(box => !string.IsNullOrWhiteSpace(box.SmartLabMaterialCode))
                .OrderByDescending(box => box.Id).ToLookup(box => box.MaterialBoxBarcode, box => box.SmartLabMaterialCode);

            return histories.ToDictionary(history => history.Id, history => history.SampleMaterialCode
                ?? codeByTaskId.GetValueOrDefault(history.StockTaskId)
                ?? codeByBarcode[history.MaterialBarcode].FirstOrDefault());
        }

        public async Task<PagedResultDto<TaskHisDetailDto>> GetPagingDetailListAsync(
    PagingTaskHisDetailInput input)
        {
            var taskHisQueryable = await _taskHisRepository.GetQueryableAsync();
            var materialBoxQueryable = await _materialBoxRepository.GetQueryableAsync();
            var materialQueryable = await _archiveRepository.GetQueryableAsync();
            var query = from taskHis in taskHisQueryable
                        join materialBox in materialBoxQueryable
                            on taskHis.MaterialBarcode equals materialBox.MaterialBoxBarcode
                        where taskHis.Id == input.TaskHisId
                        select new
                        {
                            taskHis,
                            materialBox,
                            // 实物条码与基础物料编码不同，优先通过现有物料明细关系取编码。
                            materialCode = (from detail in materialBox.Details
                                            join material in materialQueryable on detail.MaterialId equals material.Id
                                            where !detail.IsDeleted
                                            orderby detail.Id
                                            select material.MaterialCode).FirstOrDefault()
                                // 兼容旧预约直接使用基础编码作条码的记录，不截取或猜测条码。
                                ?? materialQueryable
                                    .Where(material => material.MaterialCode == materialBox.MaterialBoxBarcode)
                                    .Select(material => material.MaterialCode)
                                    .FirstOrDefault()
                        };

            var queryResult = await AsyncExecuter.ToListAsync(query);
            var smartLabCodes = await GetSmartLabCodesByHistoryIdAsync(queryResult.Select(x => x.taskHis).Take(1).ToList());
            var taskHisDetailDtos = queryResult.Select(x => new TaskHisDetailDto
            {
                Id = x.taskHis.Id,
                StockBarcode = x.taskHis.MaterialBarcode,
                GoodsCode = smartLabCodes.GetValueOrDefault(x.taskHis.Id) ?? x.materialCode,
                GoodsName = x.materialBox.MaterialBoxName,
                GoodsSpec = x.materialBox.CellModel,
                GoodsUnits = x.materialBox.MaterialUnit,
                GoodsBand = x.materialBox.RetentionPeriod,
                GoodsBatchNo = x.materialBox.MaterialPeople,
                CreationTime = x.materialBox.CreationTime
            }).ToList();

            var totalCount = taskHisDetailDtos.Count;

            return new PagedResultDto<TaskHisDetailDto>(
                totalCount,
                taskHisDetailDtos
            );
        }
        

        /// <summary>
        /// 删除用户
        /// </summary>
        //[Authorize(WarehouseManagementPermissions.TaskHisManagement.Delete)]
        //public virtual async Task DeleteAsync(IdIntInput input)
        //{
        //    await _taskHisManagement.DeleteAsync(input.Id);
        //    //await _taskHisRepository.DeleteAsync(input.Id);
        //}
       

    }
}
