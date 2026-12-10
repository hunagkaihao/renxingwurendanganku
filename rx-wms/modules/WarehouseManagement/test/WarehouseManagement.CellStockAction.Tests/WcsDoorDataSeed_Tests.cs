using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Threading;
using System.Threading.Tasks;
using Moq;
using Shouldly;
using Volo.Abp.Data;
using Volo.Abp.MultiTenancy;
using WarehouseManagement.Cells;
using WarehouseManagement.Warehouses;
using WarehouseManagement.Warehouses.Aggregates;
using Xunit;

namespace WarehouseManagement.Samples;

/// <summary>验证实体柜门初始化可重复执行，并保留现场已有配置。</summary>
public class WcsDoorDataSeed_Tests
{
    /// <summary>只补齐缺失的实体门，新门待确认规格，旧门和实验门保留。</summary>
    [Fact]
    public async Task Seed_adds_disabled_physical_doors_without_rewriting_existing_data()
    {
        var firstDoor = new Cell("12001", nameof(CellType.Station), "现场门", 1) { CellModel = "Inch3" };
        var testDoor = new Cell("11001", nameof(CellType.Station), "本地测试门", 1);
        var records = new List<Cell> { firstDoor, testDoor };
        var cells = new Mock<ICellRepository>();
        cells.Setup(repository => repository.GetListAsync(It.IsAny<Expression<Func<Cell, bool>>>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Expression<Func<Cell, bool>> filter, bool details, CancellationToken token) => records.Where(filter.Compile()).ToList());
        cells.Setup(repository => repository.InsertAsync(It.IsAny<Cell>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Cell door, bool save, CancellationToken token) => { records.Add(door); return door; });
        var warehouses = new Mock<IWarehouseRepository>();
        warehouses.Setup(repository => repository.FindByIdAsync(1, It.IsAny<bool>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Warehouse("warehouse", "无人库", default));
        var seed = new WcsDoorDataSeedContributor(cells.Object, warehouses.Object, Mock.Of<ICurrentTenant>());

        await seed.SeedAsync(new DataSeedContext());
        await seed.SeedAsync(new DataSeedContext());

        records.Where(cell => WcsDoorLayout.Contains(cell.CellCode)).Select(cell => cell.CellCode).ShouldBe(WcsDoorLayout.Codes);
        records.Count.ShouldBe(23);
        firstDoor.CellName.ShouldBe("现场门");
        firstDoor.CellModel.ShouldBe("Inch3");
        firstDoor.RunStatus.ShouldBe(CellRunStatus.Enable);
        records.Last().CellCode.ShouldBe("12022");
        records.Last().CellModel.ShouldBeEmpty();
        records.Last().RunStatus.ShouldBe(CellRunStatus.Disable);
    }
}
