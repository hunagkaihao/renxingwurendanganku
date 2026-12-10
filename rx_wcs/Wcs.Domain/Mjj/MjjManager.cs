using Microsoft.Extensions.Options;
using Volo.Abp.Domain.Services;
using Wcs.ConfigTool;

namespace Wcs.Mjj;

/// <summary>根据库位布局换算 PLC 物理列号、面号，并校验库位可达范围。</summary>
public class MjjManager : IDomainService
{
    private readonly IOptions<ConfigOptions> _options;

    public MjjManager(IOptions<ConfigOptions> options)
    {
        _options = options;
    }

    /// <summary>按 PLC 物理列和面反查 WMS 排号。面号 1 为左、2 为右，无可达排时返回 -1。</summary>
    public int GetWmsRowFromRackPosition(byte column, byte face)
    {
        if (!IsMjjPosCanReach(column, face, out _))
            return -1;

        for (int row = 1; row <= _options.Value.WmsRowCnt && row <= 99; row++)
        {
            if (GetMjjColFromWmsCellRow(row) == column && GetMjjZYNoFromCellRow(row) == face)
                return row;
        }

        return -1;
    }

    public bool IsMjjPosCanReach(byte colNo, byte zyNo, out string cannotReachReason)
    {
        cannotReachReason = string.Empty;

        int mjjColCnt = _options.Value.MjjColCnt; //密集架列数
        string fixCol = _options.Value.MjjFixColPos.ToLower(); //固定列位置
        bool fixColAvailable = _options.Value.MjjFixColAvailable; //固定列是否左右均可用
        if(colNo < 1 || colNo > mjjColCnt)
        {
            cannotReachReason = $"目标列为{colNo}，不在有效范围1~{mjjColCnt}内";
            return false;
        }

        if(zyNo != 1 && zyNo != 2)
        {
            cannotReachReason = $"左右值为{zyNo}，不在有效范围1~2内";
            return false;
        }

        if(fixCol == "left" && colNo == 1 && zyNo == 1 && !fixColAvailable)
        {
            cannotReachReason = $"密集架为左固定，且第1列左侧不能使用";
            return false;
        }

        if(fixCol == "right" && colNo == mjjColCnt && zyNo == 2 && !fixColAvailable)
        {
            cannotReachReason = $"密集架为右固定，且最右列（第{mjjColCnt}列）右侧不能使用";
            return false;
        }

        return true;
    }

    public int GetMjjColFromWmsCellRow(int cellRow)
    {
        string wmsFirstRowPos = _options.Value.WmsFirstRowPos.ToLower();
        int wmsFirstRowNo = _options.Value.WmsFirstRowNo;
        int wmsRowCnt = _options.Value.WmsRowCnt;
        int colCnt = _options.Value.MjjColCnt;
        
        if(wmsFirstRowPos != "left" && wmsFirstRowPos != "right")
            return -1;

        if(wmsFirstRowNo != 0 && wmsFirstRowNo != 1)
            return -1;

        if(cellRow > wmsRowCnt || cellRow < 1)
            return -1;

        if(wmsFirstRowPos == "left" && wmsFirstRowNo == 0)
        {
            int temp = 0;
            if(cellRow % 2 == 0) //偶数
                temp = cellRow;
            else
                temp = cellRow - 1;
            return temp / 2 + 1;
        }

        if(wmsFirstRowPos == "left" && wmsFirstRowNo == 1)
        {
            int temp = 0;
            if(cellRow % 2 == 0) //偶数
                temp = cellRow;
            else
                temp = cellRow + 1;
            return temp / 2;
        }

        if(wmsFirstRowPos == "right" && wmsFirstRowNo == 0)
        {
            int temp = 0;
            if(cellRow % 2 == 0) //偶数
                temp = cellRow;
            else
                temp = cellRow - 1;
            return colCnt - temp / 2;
        }

        if(wmsFirstRowPos == "right" && wmsFirstRowNo == 1)
        {
            int temp = 0;
            if(cellRow % 2 == 0) //偶数
                temp = cellRow;
            else
                temp = cellRow + 1;
            return colCnt - temp / 2 + 1;
        }

        return -1;
    }

    public int GetMjjZYNoFromCellRow(int cellRow)
    {
        string wmsFirstRowPos = _options.Value.WmsFirstRowPos.ToLower();
        int wmsFirstRowNo = _options.Value.WmsFirstRowNo;
        int wmsRowCnt = _options.Value.WmsRowCnt;
        int colCnt = _options.Value.MjjColCnt;
        
        if(wmsFirstRowPos != "left" && wmsFirstRowPos != "right")
            return -1;

        if(wmsFirstRowNo != 0 && wmsFirstRowNo != 1)
            return -1;

        if(cellRow > wmsRowCnt || cellRow < 1)
            return -1;

        if(wmsFirstRowPos == "left" && wmsFirstRowNo == 0)
        {
            if(cellRow % 2 == 0) //偶数
                return 1;
            else
                return 2;
        }

        if(wmsFirstRowPos == "left" && wmsFirstRowNo == 1)
        {
            if(cellRow % 2 == 0) //偶数
                return 2;
            else
                return 1;
        }

        if(wmsFirstRowPos == "right" && wmsFirstRowNo == 0)
        {
            if(cellRow % 2 == 0) //偶数
                return 2;
            else
                return 1;
        }

        if(wmsFirstRowPos == "right" && wmsFirstRowNo == 1)
        {
            if(cellRow % 2 == 0) //偶数
                return 1;
            else
                return 2;
        }

        return -1;
    }
}
