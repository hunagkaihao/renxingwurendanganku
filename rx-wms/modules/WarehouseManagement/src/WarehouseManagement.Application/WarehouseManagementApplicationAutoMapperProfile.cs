using AutoMapper;

using WarehouseManagement.MaterialBoxs.Aggregates;
using WarehouseManagement.MaterialBoxs.Dto;
using MaterialAggregate = WarehouseManagement.Material.Aggregates.Material;
using WarehouseManagement.Material.Dto;
using WarehouseManagement.Cells;
using WarehouseManagement.Cells.Dto;
using WarehouseManagement.CheckHiss.Aggregates;
using WarehouseManagement.CheckHiss.Dto;
using WarehouseManagement.Checks.Aggregates;
using WarehouseManagement.Checks.Dto;
using WarehouseManagement.Goodss.Aggregates;
using WarehouseManagement.Goodss.Dto;
using WarehouseManagement.LogFiles;
using WarehouseManagement.LogFiles.Dto;
using WarehouseManagement.Plans.Aggregates;
using WarehouseManagement.Plans.Dto;
using WarehouseManagement.RfidCodes.Aggregates;
using WarehouseManagement.RfidCodes.Dto;
using WarehouseManagement.StockTasks.Aggregates;
using WarehouseManagement.StockTasks.Dto;
using WarehouseManagement.TaskHiss.Aggregates;
using WarehouseManagement.TaskHiss.Dto;
using WarehouseManagement.Warehouses.Aggregates;
using WarehouseManagement.Warehouses.Dto;

namespace WarehouseManagement;

public class WarehouseManagementApplicationAutoMapperProfile : Profile
{
    public WarehouseManagementApplicationAutoMapperProfile()
    {
        /* You can configure your AutoMapper mapping configuration here.
         * Alternatively, you can split your mapping configurations
         * into multiple profile classes for a better organization. */
        CreateMap<CreateGoodsDto, Goods>(MemberList.None); ;
        CreateMap<Goods, CreateGoodsDto>();
        CreateMap<UpdateGoodsDto, Goods>(MemberList.None); ;
        CreateMap<Goods, UpdateGoodsDto>();
        CreateMap<Goods, GoodsDto>();


        CreateMap<MaterialBox, MaterialBoxDto>(MemberList.None)
            .ForMember(dest => dest.StockBarcode, opt => opt.MapFrom(src => src.MaterialBoxBarcode));
        CreateMap<CreateMaterialBoxDto, MaterialBox>(MemberList.None)
            .ForMember(dest => dest.MaterialBoxBarcode, opt => opt.MapFrom(src => src.StockBarcode));
        CreateMap<MaterialAggregate, MaterialDto>(MemberList.None); ;
        CreateMap<MaterialAggregate, MaterialPageDto>(MemberList.None);
        CreateMap<CreateMaterialDto, MaterialAggregate>(MemberList.None); ;
        CreateMap<CreateMaterialInputDto, MaterialAggregate>(MemberList.None);
        CreateMap<MaterialAggregate, CreateMaterialResultDto>()
            // 对外创建结果固定使用秒级、24 小时制格式，保留空时间语义。
            .ForMember(dest => dest.MaterialCreateTime, opt => opt.MapFrom(src =>
                src.MaterialCreateTime.HasValue
                    ? src.MaterialCreateTime.Value.ToString("yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture)
                    : null));
        CreateMap<MaterialBoxDetail, MaterialBoxDetailDto>(MemberList.None); ;

        CreateMap<Rfid, RfidCodeDto>();
        CreateMap<CreateRfidCodeDto, Rfid>(MemberList.None); ;

        CreateMap<CreateCellDto, Cell>(MemberList.None); 
        CreateMap<Cell, CreateCellDto>();
        CreateMap<UpdateCellDto, Cell>(MemberList.None); 
        CreateMap<Cell, UpdateCellDto>();
        CreateMap<Cell, CellDto>()
            // 库存查询在应用服务中从实物记录补充以下字段。
            .ForMember(dest => dest.MaterialBarcode, opt => opt.Ignore())
            .ForMember(dest => dest.SampleName, opt => opt.Ignore())
            .ForMember(dest => dest.MaterialType, opt => opt.Ignore())
            .ForMember(dest => dest.RetentionPeriod, opt => opt.Ignore())
            .ForMember(dest => dest.RemainingRetentionDays, opt => opt.Ignore())
            .ForMember(dest => dest.MaterialInDate, opt => opt.Ignore());


        CreateMap<CreateStockTaskDto, StockTask>(MemberList.None); ;
        CreateMap<StockTask, CreateStockTaskDto>(MemberList.None);
        CreateMap<UpdateStockTaskDto, StockTask>(MemberList.None); ;
        CreateMap<StockTask, UpdateStockTaskDto>(MemberList.None);
        CreateMap<StockTask, StockTaskDto>(MemberList.None)
            .ForMember(dest => dest.Id, opt => opt.MapFrom(src => src.Id))
            .ForMember(dest => dest.TaskTypeCode, opt => opt.MapFrom(src => src.TaskTypeCode))
            .ForMember(dest => dest.TaskStatus, opt => opt.MapFrom(src => src.TaskStatus))
            .ForMember(dest => dest.MaterialBoxBarcode, opt => opt.MapFrom(src => src.MaterialBoxBarcode))
            .ForMember(dest => dest.MaterialBarcode, opt => opt.MapFrom(src => src.MaterialBoxBarcode))
            .ForMember(dest => dest.MaterialCode, opt => opt.MapFrom(src => src.SampleMaterialCode))
            .ForMember(dest => dest.StartCellId, opt => opt.MapFrom(src => src.StartCellId))
            .ForMember(dest => dest.StartCellCode, opt => opt.MapFrom(src => src.StartCellCode))
            .ForMember(dest => dest.EndCellId, opt => opt.MapFrom(src => src.EndCellId))
            .ForMember(dest => dest.EndCellCode, opt => opt.MapFrom(src => src.EndCellCode))
            .ForMember(dest => dest.PlanId, opt => opt.MapFrom(src => src.PlanId))
            .ForMember(dest => dest.PlanTypeCode, opt => opt.MapFrom(src => src.PlanTypeCode))
            .ForMember(dest => dest.CreationTime, opt => opt.MapFrom(src => src.CreationTime));
        CreateMap<StockTaskDto, StockTask>(MemberList.None);
        CreateMap<StockTaskDetail, PagingStockTaskDetailOutput>();
        CreateMap<StockTaskDetail, StockTaskDetailDto>(MemberList.None);

        CreateMap<TaskHis, TaskHisDto>(MemberList.None)
            .ForMember(destination => destination.MaterialBarcode,
                options => options.MapFrom(source => source.MaterialBarcode));
        CreateMap<TaskHisDetail, TaskHisDetailDto>(MemberList.None);


        CreateMap<UpdatePlanDto, Plan>(MemberList.None); ;
        CreateMap<Plan, UpdatePlanDto>();
        CreateMap<Plan, PlanDto>(MemberList.None);
        CreateMap<PlanDto, Plan>(MemberList.None);
        //CreateMap<UpdateCheckDto, Check>(MemberList.None); ;
        //CreateMap<Check, UpdateCheckDto>();
        CreateMap<Check, CheckDto>(MemberList.None);
        CreateMap<CheckDetail, CheckDetailDto>(MemberList.None);
        CreateMap<CheckDetailDto, CheckDetail>(MemberList.None);
        CreateMap<CheckHisDto, CheckHis>(MemberList.None);
        CreateMap<CheckHis, CheckHisDto>(MemberList.None);
        CreateMap<CheckDetailHisDto, CheckDetailHis>(MemberList.None);
        CreateMap<CheckDetailHis, CheckDetailHisDto>(MemberList.None);

        CreateMap<CreateWarehouseDto, Warehouse>(MemberList.None);
        CreateMap<Warehouse, CreateWarehouseDto>();
        CreateMap<UpdateWarehouseDto, Warehouse>(MemberList.None);
        CreateMap<Warehouse, UpdateWarehouseDto>();
        CreateMap<Warehouse, WarehouseDto>();

        CreateMap<CreateWarehouseAreaDto, WarehouseArea>(MemberList.None);
        CreateMap<WarehouseArea, CreateWarehouseAreaDto>();
        CreateMap<UpdateWarehouseAreaDto, WarehouseArea>(MemberList.None);
        CreateMap<WarehouseArea, UpdateWarehouseAreaDto>();
        CreateMap<WarehouseArea, WarehouseAreaDto>();


        CreateMap<LogFile, LogFileDto>();
    }
}
