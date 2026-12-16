using System;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Volo.Abp;

namespace WarehouseManagement.StockTasks;

/// <summary>按完整留样二维码向智慧实验室核对物料规格、基础物料编码和有效期。</summary>
public sealed class SmartLabSampleClient
{
    private readonly HttpClient _http;
    private readonly IConfiguration _configuration;
    private readonly ILogger<SmartLabSampleClient> _logger;

    public SmartLabSampleClient(HttpClient http, IConfiguration configuration, ILogger<SmartLabSampleClient> logger)
    {
        _http = http;
        _configuration = configuration;
        _logger = logger;
    }

    /// <summary>每次提交只请求一次，智慧实验室对命中的扫码请求计数。</summary>
    public async Task<Sample> ScanAsync(string barcode)
    {
        var section = _configuration.GetSection("SmartLabSample");
        if (!Uri.TryCreate(section["ScanUrl"], UriKind.Absolute, out var url) ||
            (url.Scheme != Uri.UriSchemeHttp && url.Scheme != Uri.UriSchemeHttps))
            throw new UserFriendlyException("请先配置智慧实验室留样校验地址");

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
            _logger.LogWarning("智慧实验室留样校验请求失败，错误类型 {ErrorType}", ex.GetType().Name);
            throw new UserFriendlyException("智慧实验室留样校验失败，请稍后重试");
        }

        if (result?.Code != 200 || result.Data == null)
            throw new UserFriendlyException(result?.Msg ?? "智慧实验室返回的留样校验结果无效");
        if (result.Data.Valid == false)
            throw new UserFriendlyException(result.Data.Message ?? "智慧实验室未找到匹配的留样条码");
        if (result.Data.Valid != true || result.Data.MaterialType is not ("ML" or "LL") ||
            string.IsNullOrWhiteSpace(result.Data.MaterialCode) || result.Data.ValidityDays is null or <= 0)
            throw new UserFriendlyException("智慧实验室返回的物料类型、物料编码或有效期无效");

        return result.Data;
    }

    /// <summary>智慧实验室扫码接口的统一响应。</summary>
    private sealed record Response(int Code, string Msg, Sample Data);

    /// <summary>预约使用的校验结果，有效期单位为天。</summary>
    public sealed record Sample(bool? Valid, string Message, string MaterialType, string MaterialCode, int? ValidityDays);
}
