using System;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using Volo.Abp;

namespace WarehouseManagement.StockTasks;

/// <summary>按完整留样二维码向智慧实验室核对物料规格、基础物料编码和有效期。</summary>
public sealed class SmartLabSampleClient
{
    private readonly HttpClient _http;
    private readonly IConfiguration _configuration;

    public SmartLabSampleClient(HttpClient http, IConfiguration configuration)
    {
        _http = http;
        _configuration = configuration;
    }

    /// <summary>每次提交只请求一次，智慧实验室对命中的扫码请求计数。</summary>
    public async Task<Sample> ScanAsync(string barcode)
    {
        var jobLog = WarehouseJobLog.For<SmartLabSampleClient>();
        var section = _configuration.GetSection("SmartLabSample");
        if (!Uri.TryCreate(section["ScanUrl"], UriKind.Absolute, out var url) ||
            (url.Scheme != Uri.UriSchemeHttp && url.Scheme != Uri.UriSchemeHttps))
        {
            jobLog.Warning("智慧实验室留样校验未发起，校验地址缺失或无效 | 条码={Barcode}", barcode);
            throw new UserFriendlyException("请先配置智慧实验室留样校验地址");
        }

        Response result;
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = JsonContent.Create(new { barcode }) };
            if (!string.IsNullOrWhiteSpace(section["BearerToken"]))
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", section["BearerToken"].Trim());
            using var response = await _http.SendAsync(request);
            response.EnsureSuccessStatusCode();
            result = await response.Content.ReadFromJsonAsync<Response>();
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException or FormatException)
        {
            // 仅记录主机和端口，避免把请求凭据或查询参数写入日志。
            var status = (ex as HttpRequestException)?.StatusCode;
            jobLog.Warning("智慧实验室留样校验请求失败 | 条码={Barcode} 目标={SmartLabHost}:{SmartLabPort} 错误类型={ErrorType} HTTP状态={HttpStatus}",
                barcode, url.Host, url.Port, ex.GetType().Name, (int?)status);
            throw new UserFriendlyException("智慧实验室留样校验失败，请稍后重试");
        }

        if (result?.Code != 200 || result.Data == null)
        {
            jobLog.Warning("智慧实验室留样校验响应无有效数据 | 条码={Barcode} 业务状态码={BusinessCode}", barcode, result?.Code);
            throw new UserFriendlyException(result?.Msg ?? "智慧实验室返回的留样校验结果无效");
        }
        if (result.Data.Valid == false)
        {
            jobLog.Warning("智慧实验室留样校验未通过 | 条码={Barcode} 业务状态码={BusinessCode}", barcode, result.Code);
            throw new UserFriendlyException(result.Data.Message ?? "智慧实验室未找到匹配的留样条码");
        }
        // 智慧实验室可返回简写，留样预约和库位分配统一使用 ML 或 LL。
        var materialType = result.Data.MaterialType switch
        {
            "M" or "ML" => "ML",
            "L" or "LL" => "LL",
            _ => null
        };
        if (result.Data.Valid != true || materialType == null ||
            string.IsNullOrWhiteSpace(result.Data.MaterialCode) || result.Data.ValidityDays is null or <= 0)
        {
            jobLog.Warning("智慧实验室留样校验返回的物料数据无效 | 条码={Barcode} 校验通过={Valid} 类型有效={ValidMaterialType} 有物料编码={HasMaterialCode} 有效期天数={ValidityDays}",
                barcode, result.Data.Valid, materialType != null,
                !string.IsNullOrWhiteSpace(result.Data.MaterialCode), result.Data.ValidityDays);
            throw new UserFriendlyException("智慧实验室返回的物料类型、物料编码或有效期无效");
        }

        return result.Data with { MaterialType = materialType };
    }

    /// <summary>智慧实验室扫码接口的统一响应。</summary>
    private sealed record Response(int Code, string Msg, Sample Data);

    /// <summary>预约使用的校验结果，有效期单位为天。</summary>
    public sealed record Sample(bool? Valid, string Message, string MaterialType, string MaterialCode, int? ValidityDays);
}
