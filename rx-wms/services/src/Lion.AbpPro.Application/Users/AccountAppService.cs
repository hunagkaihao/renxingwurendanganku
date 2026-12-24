using System;
using System.Collections.Generic;
using System.IdentityModel.Tokens.Jwt;
using System.Linq;
using System.Net.Http;
using System.Security.Claims;
using System.Text;
using System.Threading.Tasks;
using System.Threading;
using Lion.AbpPro.ConfigurationOptions;
using Lion.AbpPro.Users.Dtos;
using IdentityModel;
using Lion.AbpPro.Extension.Customs.Dtos;
using Lion.AbpPro.Extension.Customs.Http;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using Volo.Abp;
using Volo.Abp.Auditing;
using Volo.Abp.Identity;
using Volo.Abp.MultiTenancy;
using Volo.Abp.Security.Claims;
using WarehouseManagement;

namespace Lion.AbpPro.Users
{
    public class AccountAppService : AbpProAppService, IAccountAppService
    {
        private readonly IdentityUserManager _userManager;
        private readonly JwtOptions _jwtOptions;

        private readonly Microsoft.AspNetCore.Identity.SignInManager<Volo.Abp.Identity.IdentityUser>
            _signInManager;

        private readonly IHttpClientFactory _httpClientFactory;
        private readonly ICurrentTenant _currentTenant;
        private readonly IHttpContextAccessor _contextAccessor;
        /// <summary>识别设备身份并解析数据库中的用户绑定。</summary>
        private readonly BiometricLoginService _biometricLoginService;


        public AccountAppService(
            IdentityUserManager userManager,
            IOptionsSnapshot<JwtOptions> jwtOptions,
            Microsoft.AspNetCore.Identity.SignInManager<IdentityUser> signInManager,
            IHttpClientFactory httpClientFactory, ICurrentTenant currentTenant,
            IHttpContextAccessor contextAccessor,
            BiometricLoginService biometricLoginService)
        {
            _userManager = userManager;
            _jwtOptions = jwtOptions.Value;
            _signInManager = signInManager;
            _httpClientFactory = httpClientFactory;
            _currentTenant = currentTenant;
            _contextAccessor = contextAccessor;
            _biometricLoginService = biometricLoginService;
        }


        public Task<LoginOutput> LoginAsync(LoginInput input) => RecordLoginAsync("账号密码", async attempt =>
        {
            attempt.Account = input.Name;
            var result = await _signInManager.PasswordSignInAsync(input.Name, input.Password, false, true);
            if (result.IsNotAllowed)
            {
                attempt.Reason = "当前账号不允许登录";
                throw new UserFriendlyException("当前用户已锁定");
            }

            if (!result.Succeeded)
            {
                attempt.Reason = result.IsLockedOut ? "账号已锁定" :
                    result.RequiresTwoFactor ? "需要额外身份验证" : "账号或密码不匹配";
                throw new UserFriendlyException("用户名或者密码错误");
            }
            
            var user = await _userManager.FindByNameAsync(input.Name);
            return await BuildResult(user, attempt);
        });

        /// <summary>通过服务端真实识别和绑定账号登录，沿用账号状态、角色及 JWT 签发规则。</summary>
        [DisableAuditing]
        public Task<LoginOutput> BiometricLoginAsync(BiometricLoginInput input, CancellationToken cancellationToken = default)
            => RecordLoginAsync(input?.Method switch { "face" => "人脸", "vein" => "指静脉", _ => "生物识别" }, async attempt =>
        {
            // 识别服务的返回内容可能包含设备信息，日志只记录受控的失败阶段。
            attempt.Reason = "识别或账号绑定核验未通过";
            var userId = await _biometricLoginService.RecognizeUserIdAsync(input, cancellationToken);
            attempt.UserId = userId;
            var user = await _userManager.FindByIdAsync(userId.ToString());
            if (user != null && user.TenantId != _currentTenant.Id)
            {
                attempt.Reason = "绑定账号与当前租户不一致";
                throw new UserFriendlyException("绑定账号与当前租户不一致，请联系管理员。");
            }
            cancellationToken.ThrowIfCancellationRequested();
            return await BuildResult(user, attempt);
        });

        /// <summary>按账号 ID 处理旧版登录入口，并区分其日志来源。</summary>
        public Task<LoginOutput> FaceLoginAsync(string input) => RecordLoginAsync("用户ID", async attempt =>
        {
            var user = await _userManager.FindByIdAsync(input);
            return await BuildResult(user, attempt);
        });

        [DisableAuditing]
        public Task<LoginOutput> StsLoginAsync(string accessToken) => RecordLoginAsync("STS", async attempt =>
        {
            attempt.Reason = "外部认证未通过";
            // 通过access token 获取用户信息
            Dictionary<string, string> headers = new Dictionary<string, string>
                { { "Authorization", $"Bearer {accessToken}" } };
            var response =
                await _httpClientFactory.GetAsync<LoginStsOutput>(HttpClientNameConsts.Sts,
                    "connect/userinfo", headers);
            attempt.Account = response.name;
            var user = await _userManager.FindByNameAsync(response.name);
            if (user != null && !user.IsActive)
            {
                attempt.UserId = user.Id;
                attempt.Reason = "账号已停用";
                throw new UserFriendlyException("当前用户已锁定");
            }
            return await BuildResult(user, attempt);
        });

        /// <summary>核对账号资料并签发令牌，同时留下可用于记录结果的账号和失败阶段。</summary>
        private async Task<LoginOutput> BuildResult(IdentityUser user, LoginAttempt attempt)
        {
            if (user == null)
            {
                attempt.Reason = "WMS 账号不存在";
                throw new UserFriendlyException("绑定的 WMS 账号不存在，请联系管理员。");
            }
            attempt.Account = user.UserName;
            attempt.UserId = user.Id;
            // LockoutEnabled 只表示允许锁定，实际锁定状态由 Identity 的结束时间判断。
            if (!user.IsActive || !await _signInManager.CanSignInAsync(user)
                || await _userManager.IsLockedOutAsync(user))
            {
                attempt.Reason = "账号已停用、锁定或不允许登录";
                throw new UserFriendlyException("当前用户已停用、锁定或不允许登录。");
            }
            var roles = await _userManager.GetRolesAsync(user);
            if (roles == null || roles.Count == 0)
            {
                attempt.Reason = "账号未分配角色";
                throw new UserFriendlyException("当前用户未分配角色");
            }
            var token = GenerateJwt(user.Id, user.UserName, user.Name, user.Email,
                user.TenantId.ToString(), roles.ToList());
            var loginOutput = ObjectMapper.Map<IdentityUser, LoginOutput>(user);
            loginOutput.Token = token;
            loginOutput.Roles = roles.ToList();
            return loginOutput;
        }

        /// <summary>将登录结果写入 WMS 作业日志，只使用受控原因和必要的会话信息。</summary>
        private async Task<LoginOutput> RecordLoginAsync(string method, Func<LoginAttempt, Task<LoginOutput>> login)
        {
            var attempt = new LoginAttempt();
            var http = _contextAccessor.HttpContext;
            var source = http?.Request.Path.StartsWithSegments("/Login") == true ? "后台登录页" : "登录接口";
            var ip = http?.Connection.RemoteIpAddress?.ToString();
            var log = WarehouseJobLog.For<AccountAppService>()
                .ForContext("LoginSource", source)
                .ForContext("TenantId", _currentTenant.Id)
                .ForContext("TraceId", http?.TraceIdentifier);
            try
            {
                var result = await login(attempt);
                log.Information("WMS 登录成功 | 方式={LoginMethod} 账号={Account} 用户ID={AccountId} 来源={LoginSource} IP={SourceIp}",
                    method, attempt.SafeAccount, attempt.UserId, source, ip);
                return result;
            }
            catch (UserFriendlyException)
            {
                log.Warning("WMS 登录失败 | 方式={LoginMethod} 账号={Account} 用户ID={AccountId} 来源={LoginSource} IP={SourceIp} 原因={Reason}",
                    method, attempt.SafeAccount, attempt.UserId, source, ip, attempt.Reason);
                throw;
            }
            catch (OperationCanceledException)
            {
                log.Information("WMS 登录取消 | 方式={LoginMethod} 账号={Account} 用户ID={AccountId} IP={SourceIp}",
                    method, attempt.SafeAccount, attempt.UserId, ip);
                throw;
            }
            catch (Exception error)
            {
                log.Error("WMS 登录异常 | 方式={LoginMethod} 账号={Account} 用户ID={AccountId} IP={SourceIp} 异常类型={ErrorType}",
                    method, attempt.SafeAccount, attempt.UserId, ip, error.GetType().Name);
                throw;
            }
        }

        /// <summary>单次登录尝试中可写入日志的账号和失败阶段。</summary>
        private sealed class LoginAttempt
        {
            /// <summary>已识别的账号，密码登录失败时为请求中的账号名。</summary>
            public string Account { get; set; }
            /// <summary>已匹配的 WMS 用户标识，未识别到用户时为空。</summary>
            public Guid? UserId { get; set; }
            /// <summary>服务端生成的失败原因，避免写入设备响应或异常正文。</summary>
            public string Reason { get; set; } = "登录校验未通过";
            /// <summary>去除换行等控制字符并限制长度，避免异常输入破坏日志格式。</summary>
            public string SafeAccount => string.IsNullOrWhiteSpace(Account) ? "未识别" :
                new string(Account.Where(value => !char.IsControl(value)).Take(256).ToArray());
        }

        /// <summary>
        /// 生成jwt token
        /// </summary>
        /// <returns></returns>
        private string GenerateJwt(Guid userId, string userName, string name, string email,
            string tenantId, List<string> roles)
        {
            var dateNow = DateTime.Now;
            var expirationTime = dateNow + TimeSpan.FromHours(_jwtOptions.ExpirationTime);
            var key = Encoding.ASCII.GetBytes(_jwtOptions.SecurityKey);

            var claims = new List<Claim>
            {
                new Claim(JwtClaimTypes.Audience, _jwtOptions.Audience),
                new Claim(JwtClaimTypes.Issuer, _jwtOptions.Issuer),
                new Claim(AbpClaimTypes.UserId, userId.ToString()),
                new Claim(AbpClaimTypes.Name, name ?? string.Empty),
                new Claim(AbpClaimTypes.UserName, userName),
                new Claim(AbpClaimTypes.Email, email ?? string.Empty),
                new Claim(AbpClaimTypes.TenantId, tenantId)
            };

            foreach (var item in roles)
            {
                claims.Add(new Claim(JwtClaimTypes.Role, item));
            }

            var tokenDescriptor = new SecurityTokenDescriptor()
            {
                Subject = new ClaimsIdentity(claims),
                Expires = expirationTime,
                SigningCredentials = new SigningCredentials(new SymmetricSecurityKey(key),
                    SecurityAlgorithms.HmacSha256Signature)
            };
            var handler = new JwtSecurityTokenHandler();
            var token = handler.CreateToken(tokenDescriptor);
            return handler.WriteToken(token);
        }
    }
}
