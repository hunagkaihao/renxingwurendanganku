using System;
using System.Linq;
using System.Net.Http;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Lion.AbpPro.ConfigurationOptions;
using Lion.AbpPro.Extension.Customs.Dtos;
using Lion.AbpPro.Users.Dtos;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;
using Volo.Abp;
using Volo.Abp.Application.Dtos;
using Volo.Abp.Auditing;
using Volo.Abp.Authorization;
using Volo.Abp.Domain.Repositories;
using Volo.Abp.Identity;
using Volo.Abp.MultiTenancy;
using Volo.Abp.Uow;
using IdentityUser = Volo.Abp.Identity.IdentityUser;

namespace Lion.AbpPro.Users
{
    /// <summary>在服务端校验管理员身份，编排账号创建、设备录入和可登录绑定的启用。</summary>
    // 管理员角色由每个公开方法的 EnsureAdmin 使用 ABP CurrentUser 检查，与应用配置返回的角色一致。
    [Authorize]
    [Authorize(IdentityPermissions.Users.Default)]
    [Authorize(IdentityPermissions.Users.Update)]
    public class TerminalRegistrationAppService : AbpProAppService, ITerminalRegistrationAppService
    {
        /// <summary>同一 WMS 实例内串行录入，避免对同一设备并发采集或重复写入。</summary>
        private static readonly SemaphoreSlim EnrollmentGate = new(1, 1);
        /// <summary>兼容 ClientApi 响应的属性大小写。</summary>
        private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };
        /// <summary>复用现有用户管理权限、账号校验和创建逻辑。</summary>
        private readonly IUserAppService _users;
        /// <summary>取得可分配的现有角色。</summary>
        private readonly IIdentityRoleAppService _roles;
        /// <summary>核对目标人员所属租户与账号状态。</summary>
        private readonly IIdentityUserRepository _userRepository;
        /// <summary>维护录入编号及其所属账号。</summary>
        private readonly IRepository<UserBiometricBinding, Guid> _bindings;
        /// <summary>分别提交编号预留与最终启用，外部设备调用失败也保留编号归属。</summary>
        private readonly IUnitOfWorkManager _workManager;
        /// <summary>创建访问受信任本地设备服务的客户端。</summary>
        private readonly IHttpClientFactory _clients;
        /// <summary>设备服务地址及人脸请求超时配置。</summary>
        private readonly BiometricLoginOptions _options;
        /// <summary>持久化人脸和指静脉编号序列，跨租户及 WMS 实例避免同类编号重复分配。</summary>
        private readonly IBiometricNumberAllocator _biometricNumbers;
        /// <summary>为无邮箱的一体机人员复用账号、密码和角色的领域校验。</summary>
        private readonly IdentityUserManager _userManager;
        /// <summary>加载当前租户的密码及账号规则，不修改全局 Identity 配置。</summary>
        private readonly IOptions<IdentityOptions> _identityOptions;

        /// <summary>注入账号、角色、绑定仓储、工作单元及设备服务配置。</summary>
        public TerminalRegistrationAppService(IUserAppService users, IIdentityRoleAppService roles,
            IIdentityUserRepository userRepository, IRepository<UserBiometricBinding, Guid> bindings,
            IUnitOfWorkManager workManager, IHttpClientFactory clients, IOptionsSnapshot<BiometricLoginOptions> options,
            IBiometricNumberAllocator biometricNumbers, IdentityUserManager userManager,
            IOptions<IdentityOptions> identityOptions)
        {
            _users = users;
            _roles = roles;
            _userRepository = userRepository;
            _bindings = bindings;
            _workManager = workManager;
            _clients = clients;
            _options = options.Value;
            _biometricNumbers = biometricNumbers;
            _userManager = userManager;
            _identityOptions = identityOptions;
        }

        /// <summary>显式检查当前登录者角色，避免仅依赖前端入口或可伪造的 Cookie。</summary>
        private void EnsureAdmin()
        {
            if (!CurrentUser.IsAuthenticated || !CurrentUser.IsInRole("admin"))
                throw new AbpAuthorizationException("请使用管理员账号登录后进行人员注册。");
        }

        /// <inheritdoc />
        public Task<bool> CheckAccessAsync()
        {
            EnsureAdmin();
            return Task.FromResult(true);
        }

        /// <inheritdoc />
        public Task<PagedResultDto<IdentityUserDto>> GetUsersAsync(PagingUserListInput input)
        {
            EnsureAdmin();
            return _users.ListAsync(input);
        }

        /// <inheritdoc />
        public Task<ListResultDto<IdentityRoleDto>> GetRolesAsync()
        {
            EnsureAdmin();
            return _roles.GetAllListAsync();
        }

        /// <inheritdoc />
        [Authorize(IdentityPermissions.Users.Create)]
        public async Task<IdentityUserDto> CreateUserAsync(CreateTerminalUserInput input)
        {
            EnsureAdmin();
            if (input == null || input.RoleNames == null || !input.RoleNames.Any())
                throw new UserFriendlyException("请至少为新人员分配一个角色，否则无法登录。");
            if (!string.IsNullOrEmpty(input.Email))
                return await _users.CreateAsync(new IdentityUserCreateDto
                {
                    UserName = input.UserName.Trim(), Name = input.Name.Trim(), Email = input.Email,
                    Password = input.Password, RoleNames = input.RoleNames, IsActive = true
                });

            await _identityOptions.SetAsync();
            var originalOptions = _userManager.Options;
            try
            {
                // 只替换当前作用域管理器的选项引用，空邮箱不参与唯一性检查；密码和账号规则完整保留。
                // 不能直接修改 originalOptions.User，否则会影响使用同一配置对象的其他请求。
                _userManager.Options = new IdentityOptions
                {
                    ClaimsIdentity = originalOptions.ClaimsIdentity, Password = originalOptions.Password,
                    Lockout = originalOptions.Lockout, SignIn = originalOptions.SignIn,
                    Tokens = originalOptions.Tokens, Stores = originalOptions.Stores,
                    User = new UserOptions
                    {
                        AllowedUserNameCharacters = originalOptions.User.AllowedUserNameCharacters,
                        RequireUniqueEmail = false
                    }
                };
                // ABP 5.1 的实体构造函数不接受 null，未填写邮箱存为空字符串，不生成虚构邮箱。
                var user = new IdentityUser(GuidGenerator.Create(), input.UserName.Trim(), string.Empty, CurrentTenant.Id)
                {
                    Name = input.Name.Trim()
                };
                (await _userManager.CreateAsync(user, input.Password)).CheckErrors();
                (await _userManager.SetRolesAsync(user, input.RoleNames)).CheckErrors();
                await CurrentUnitOfWork.SaveChangesAsync();
                return ObjectMapper.Map<IdentityUser, IdentityUserDto>(user);
            }
            finally
            {
                _userManager.Options = originalOptions;
            }
        }

        /// <inheritdoc />
        public async Task<UserBiometricBindingDto> EnrollAsync(Guid userId, EnrollUserBiometricInput input)
        {
            EnsureAdmin();
            if (input == null || (input.Method != "face" && input.Method != "vein"))
                throw new UserFriendlyException("请选择有效的录入方式。");
            if (input.OperationId == Guid.Empty)
                throw new UserFriendlyException("录入操作标识无效，请重新开始本次录入。");
            if (input.Method == "face" && string.IsNullOrWhiteSpace(input.ImageData))
                throw new UserFriendlyException("请先开启外接摄像头并拍摄人脸。");
            var user = userId == Guid.Empty ? null : await _userRepository.FindAsync(userId);
            if (user == null || user.IsDeleted || user.TenantId != CurrentTenant.Id || !user.IsActive)
                throw new UserFriendlyException("请选择当前租户中有效且已启用的 WMS 人员。");
            if (!Uri.TryCreate(_options.ServiceUrl, UriKind.Absolute, out var serviceUri)
                || (serviceUri.Scheme != "http" && serviceUri.Scheme != "https")
                || _options.TimeoutSeconds < 5 || _options.TimeoutSeconds > 120)
                throw new UserFriendlyException("识别服务地址或超时配置无效，请联系管理员。");
            if (!await EnrollmentGate.WaitAsync(0))
                throw new UserFriendlyException("正在录入其他人员，请等待本次录入结束。");
            var veinLocked = false;
            try
            {
                if (input.Method == "vein")
                {
                    veinLocked = await BiometricLoginService.VeinGate.WaitAsync(0);
                    if (!veinLocked) throw new UserFriendlyException("指静脉设备正在识别或录入，请稍后重试。");
                    // 新页面依赖实时提示，先确认设备程序支持进度接口，再预留编号和开始采集。
                    if (input.OperationId.HasValue)
                        await ReadDeviceEnrollmentProgressAsync(serviceUri, userId, input.OperationId.Value);
                }
                var bindingId = await ReserveIdentifierAsync(userId, input);
                await EnrollDeviceAsync(serviceUri, userId, input);
                // 仅设备明确确认成功后启用；超时、采集失败或断线均保留停用的编号以便核查重试。
                using (var work = _workManager.Begin(requiresNew: true, isTransactional: true))
                {
                    var binding = await _bindings.GetAsync(bindingId);
                    if (binding.UserId != userId || binding.TenantId != CurrentTenant.Id
                        || (input.Method == "face" ? binding.FaceId : binding.FingerId) != input.Identifier)
                        throw new UserFriendlyException("录入期间绑定已变更，请联系管理员核查设备编号。");
                    binding.UpdateIdentifiers(binding.FaceId, binding.FingerId, true);
                    await _bindings.UpdateAsync(binding, autoSave: true);
                    await work.CompleteAsync();
                    return new UserBiometricBindingDto
                    {
                        Id = binding.Id, UserId = binding.UserId, FaceId = binding.FaceId,
                        FingerId = binding.FingerId, IsEnabled = binding.IsEnabled,
                        ConcurrencyStamp = binding.ConcurrencyStamp
                    };
                }
            }
            finally
            {
                if (veinLocked) BiometricLoginService.VeinGate.Release();
                EnrollmentGate.Release();
            }
        }

        /// <inheritdoc />
        [Authorize(IdentityPermissions.Users.Delete)]
        [DisableAuditing]
        [UnitOfWork(IsDisabled = true)]
        public virtual async Task DeleteUserAsync(Guid userId, DeleteTerminalUserInput input)
        {
            EnsureAdmin();
            if (userId == Guid.Empty || userId == CurrentUser.Id)
                throw new UserFriendlyException("请选择其他 WMS 人员，当前登录账号不能删除自己。");
            await VerifyAdministratorPasswordAsync(input?.Password);

            if (!await EnrollmentGate.WaitAsync(0))
                throw new UserFriendlyException("已有人员录入或删除操作进行中，请稍后重试。");
            try
            {
                using var work = _workManager.Begin(requiresNew: true, isTransactional: true);
                var user = await _userRepository.FindAsync(userId);
                if (user == null || user.IsDeleted || user.TenantId != CurrentTenant.Id)
                    throw new UserFriendlyException("请选择当前租户中的 WMS 人员。");

                // 账号删除时停用其登录绑定，保留设备模板编号和历史关联。
                var bindings = await _bindings.GetListAsync(binding =>
                    binding.UserId == userId && binding.TenantId == CurrentTenant.Id && binding.IsEnabled);
                foreach (var binding in bindings)
                {
                    binding.UpdateIdentifiers(binding.FaceId, binding.FingerId, isEnabled: false);
                    await _bindings.UpdateAsync(binding);
                }
                await _users.DeleteAsync(new IdInput { Id = userId });
                await work.CompleteAsync();
            }
            finally
            {
                EnrollmentGate.Release();
            }
        }

        /// <inheritdoc />
        [DisableAuditing]
        [UnitOfWork(IsDisabled = true)]
        public virtual async Task ResetPasswordAsync(Guid userId, ResetTerminalUserPasswordInput input)
        {
            EnsureAdmin();
            if (userId == Guid.Empty)
                throw new UserFriendlyException("请选择要重设密码的 WMS 人员。");
            if (string.IsNullOrEmpty(input?.NewPassword))
                throw new UserFriendlyException("请输入新密码。");

            var userManager = await VerifyAdministratorPasswordAsync(input.AdministratorPassword);
            using var work = _workManager.Begin(requiresNew: true, isTransactional: true);
            var user = await _userRepository.FindAsync(userId);
            if (user == null || user.IsDeleted || user.TenantId != CurrentTenant.Id)
                throw new UserFriendlyException("请选择当前租户中的 WMS 人员。");

            await _identityOptions.SetAsync();
            var originalOptions = userManager.Options;

            try
            {
                userManager.Options = new IdentityOptions
                {
                    ClaimsIdentity = originalOptions.ClaimsIdentity,
                    Password = originalOptions.Password,
                    Lockout = originalOptions.Lockout,
                    SignIn = originalOptions.SignIn,
                    Tokens = originalOptions.Tokens,
                    Stores = originalOptions.Stores,
                    User = new UserOptions
                    {
                        AllowedUserNameCharacters =
                            originalOptions.User.AllowedUserNameCharacters,
                        RequireUniqueEmail = false
                    }
                };

                var resetToken = await userManager
                    .GeneratePasswordResetTokenAsync(user);

                var result = await userManager.ResetPasswordAsync(
                    user, resetToken, input.NewPassword);

                if (!result.Succeeded)
                    throw new UserFriendlyException(
                        result.Errors.FirstOrDefault()?.Description
                        ?? "密码重设失败，请检查 WMS 密码规则。");

                await work.CompleteAsync();
            }
            finally
            {
                userManager.Options = originalOptions;
            }
        }

        /// <summary>核对真实管理员身份并单独保存登录失败计数，避免后续业务异常回滚锁定记录。</summary>
        private async Task<UserManager<IdentityUser>> VerifyAdministratorPasswordAsync(string password)
        {
            if (string.IsNullOrEmpty(password))
                throw new UserFriendlyException("请输入当前管理员的登录密码。");

            var signInManager = LazyServiceProvider.LazyGetRequiredService<SignInManager<IdentityUser>>();
            SignInResult result;
            using (var verification = _workManager.Begin(requiresNew: true, isTransactional: true))
            {
                var administrator = await _userRepository.FindAsync(CurrentUser.Id.Value);
                if (administrator == null || administrator.IsDeleted || !administrator.IsActive || administrator.TenantId != CurrentTenant.Id ||
                    !await signInManager.UserManager.IsInRoleAsync(administrator, "admin"))
                    throw new AbpAuthorizationException("当前管理员会话已失效。");

                result = await signInManager.CheckPasswordSignInAsync(administrator, password, lockoutOnFailure: true);
                await verification.CompleteAsync();
            }
            if (!result.Succeeded)
                throw new UserFriendlyException(result.IsLockedOut ? "当前管理员账号已锁定。" : "管理员密码不正确或当前账号不允许登录。");
            return signInManager.UserManager;
        }

        /// <inheritdoc />
        public async Task DeleteFeatureAsync(Guid userId, Guid bindingId, string method)
        {
            EnsureAdmin();
            if (method is not ("face" or "vein"))
                throw new UserFriendlyException("请选择要删除的人脸或指静脉。");
            var user = await _userRepository.FindAsync(userId);
            if (user == null || user.IsDeleted || user.TenantId != CurrentTenant.Id)
                throw new UserFriendlyException("请选择当前租户中的 WMS 人员。");
            if (!Uri.TryCreate(_options.ServiceUrl, UriKind.Absolute, out var serviceUri)
                || (serviceUri.Scheme != "http" && serviceUri.Scheme != "https")
                || _options.TimeoutSeconds < 5 || _options.TimeoutSeconds > 120)
                throw new UserFriendlyException("识别服务地址或超时配置无效，请联系管理员。");
            if (!await EnrollmentGate.WaitAsync(0))
                throw new UserFriendlyException("已有特征录入或删除操作进行中，请稍后重试。");

            var veinLocked = false;
            try
            {
                if (method == "vein")
                {
                    veinLocked = await BiometricLoginService.VeinGate.WaitAsync(0);
                    if (!veinLocked) throw new UserFriendlyException("指静脉设备正在使用，请稍后重试。");
                }
                using var work = _workManager.Begin(requiresNew: true, isTransactional: true);
                var binding = await _bindings.FindAsync(bindingId);
                if (binding == null || binding.UserId != userId || binding.TenantId != CurrentTenant.Id)
                    throw new UserFriendlyException("此特征不属于所选人员，请刷新绑定。");
                var identifier = method == "face" ? binding.FaceId : binding.FingerId;
                if (!identifier.HasValue)
                    throw new UserFriendlyException("该特征已解除绑定，请刷新绑定。");

                await DeleteDeviceFeatureAsync(serviceUri, method, identifier.Value);
                int? faceId = method == "face" ? null : binding.FaceId;
                int? fingerId = method == "vein" ? null : binding.FingerId;
                if (faceId.HasValue || fingerId.HasValue)
                {
                    binding.UpdateIdentifiers(faceId, fingerId, binding.IsEnabled);
                    await _bindings.UpdateAsync(binding, autoSave: true);
                }
                else
                {
                    await _bindings.DeleteAsync(binding, autoSave: true);
                }
                await work.CompleteAsync();
            }
            finally
            {
                if (veinLocked) BiometricLoginService.VeinGate.Release();
                EnrollmentGate.Release();
            }
        }

        /// <summary>仅在设备确认目标编号已删除后继续清理 WMS 绑定。</summary>
        private async Task DeleteDeviceFeatureAsync(Uri serviceUri, string method, int identifier)
        {
            using var client = _clients.CreateClient();
            client.BaseAddress = new Uri(serviceUri.AbsoluteUri.TrimEnd('/') + "/");
            client.Timeout = TimeSpan.FromSeconds(_options.TimeoutSeconds);
            try
            {
                using var response = method == "face"
                    ? await client.PostAsJsonAsync("Face/FaceDelete", new { UserId = identifier.ToString() })
                    : await client.PostAsJsonAsync("Vein/VeinDeleteResult", new { VeinId = identifier });
                response.EnsureSuccessStatusCode();
                var result = await response.Content.ReadFromJsonAsync<DeviceEnrollmentResult>(JsonOptions);
                bool removed = method == "face" ? result?.Errno == 0
                    : result?.Success == true && result.FingerId == identifier;
                if (!removed)
                    throw new UserFriendlyException(result?.Msg ?? "设备未确认删除成功，绑定已保留。");
            }
            catch (Exception error) when (error is HttpRequestException or OperationCanceledException or JsonException)
            {
                throw new UserFriendlyException("无法确认设备删除结果，绑定已保留。请检查识别服务后重试。");
            }
        }

        /// <inheritdoc />
        public async Task<UserBiometricEnrollmentProgressDto> GetEnrollmentProgressAsync(Guid userId, Guid operationId)
        {
            EnsureAdmin();
            if (operationId == Guid.Empty) throw new UserFriendlyException("录入操作标识无效。");
            var user = userId == Guid.Empty ? null : await _userRepository.FindAsync(userId);
            if (user == null || user.IsDeleted || user.TenantId != CurrentTenant.Id)
                throw new UserFriendlyException("指定人员不存在或不属于当前租户。");
            if (!Uri.TryCreate(_options.ServiceUrl, UriKind.Absolute, out var serviceUri)
                || (serviceUri.Scheme != "http" && serviceUri.Scheme != "https"))
                throw new UserFriendlyException("识别服务地址无效，请联系管理员。");
            return await ReadDeviceEnrollmentProgressAsync(serviceUri, userId, operationId);
        }

        /// <summary>读取设备进度并检查接口版本；仅带业务码的 404 表示操作尚未创建，旧程序缺少路由时明确拒绝。</summary>
        private async Task<UserBiometricEnrollmentProgressDto> ReadDeviceEnrollmentProgressAsync(Uri serviceUri, Guid userId, Guid operationId)
        {
            using var client = _clients.CreateClient();
            client.BaseAddress = new Uri(serviceUri.AbsoluteUri.TrimEnd('/') + "/");
            client.Timeout = TimeSpan.FromSeconds(5);
            try
            {
                using var response = await client.GetAsync($"Vein/VeinRegisterProgress?operationId={operationId:D}");
                if (response.StatusCode == HttpStatusCode.NotFound)
                {
                    var body = await response.Content.ReadAsStringAsync();
                    if (!string.IsNullOrWhiteSpace(body))
                    {
                        using var document = JsonDocument.Parse(body);
                        if (document.RootElement.ValueKind == JsonValueKind.Object
                            && document.RootElement.TryGetProperty("code", out var code)
                            && code.ValueKind == JsonValueKind.String && code.GetString() == "VeinRegistrationNotFound")
                            return new UserBiometricEnrollmentProgressDto { OperationId = operationId };
                    }
                    throw new UserFriendlyException("设备程序缺少指静脉实时进度接口，请更新并重启 ClientApi 后再录入。");
                }
                response.EnsureSuccessStatusCode();
                var progress = await response.Content.ReadFromJsonAsync<UserBiometricEnrollmentProgressDto>(JsonOptions);
                if (progress == null || progress.OperationId != operationId
                    || !Guid.TryParse(progress.UserId, out var ownerId) || ownerId != userId)
                    throw new UserFriendlyException("采集进度不属于当前人员，请重新进入录入页面。");
                if (progress.IsComplete && progress.Success == true)
                {
                    progress.Stage = "binding";
                    progress.Message = "六次采集及设备写入已完成，正在绑定 WMS 账号，请稍候。";
                }
                return progress;
            }
            catch (HttpRequestException) { throw new UserFriendlyException("暂时无法获取采集提示，请保持当前页面并查看设备终端提示。"); }
            catch (OperationCanceledException) { throw new UserFriendlyException("采集进度查询超时，请保持当前页面并查看设备终端提示。"); }
            catch (JsonException) { throw new UserFriendlyException("采集进度格式异常，请检查设备服务版本。"); }
        }

        /// <summary>在独立事务中自动分配编号，优先沿用同一人员同类特征的失败预留，唯一索引防止重复归属。</summary>
        private async Task<Guid> ReserveIdentifierAsync(Guid userId, EnrollUserBiometricInput input)
        {
            using var work = _workManager.Begin(requiresNew: true, isTransactional: true);
            UserBiometricBinding binding;
            using (DataFilter.Disable<IMultiTenant>())
            {
                // 只重用同类特征的独立停用预留，避免重录时意外启用包含另一类特征的组合绑定。
                var pending = await _bindings.GetListAsync(item => item.UserId == userId
                    && item.TenantId == CurrentTenant.Id && !item.IsEnabled
                    && (input.Method == "face" ? item.FaceId.HasValue && !item.FingerId.HasValue
                        : item.FingerId.HasValue && !item.FaceId.HasValue));
                binding = pending.OrderBy(item => item.CreationTime)
                    .ThenBy(item => input.Method == "face" ? item.FaceId : item.FingerId).FirstOrDefault();
                var reservedNumber = input.Method == "face" ? binding?.FaceId : binding?.FingerId;
                // 两种录入均忽略旧客户端传入的编号；编号与预留记录必须在同一事务内提交。
                input.Identifier = reservedNumber ?? await _biometricNumbers.AllocateAsync(input.Method);
            }
            if (binding == null)
            {
                binding = new UserBiometricBinding(GuidGenerator.Create(), userId, CurrentTenant.Id,
                    input.Method == "face" ? input.Identifier : null,
                    input.Method == "vein" ? input.Identifier : null, false);
                await _bindings.InsertAsync(binding, autoSave: true);
            }
            await work.CompleteAsync();
            return binding.Id;
        }

        /// <summary>调用 ClientApi 录入并检查业务成功码；指静脉六次采集最多等待 240 秒，不自动重试。</summary>
        private async Task EnrollDeviceAsync(Uri serviceUri, Guid userId, EnrollUserBiometricInput input)
        {
            using var client = _clients.CreateClient();
            client.BaseAddress = new Uri(serviceUri.AbsoluteUri.TrimEnd('/') + "/");
            client.Timeout = TimeSpan.FromSeconds(input.Method == "vein" ? 240 : _options.TimeoutSeconds);
            try
            {
                var veinPath = $"Vein/VeinRegisterResult?userId={userId:D}&fingerId={input.Identifier}";
                if (input.OperationId.HasValue) veinPath += $"&operationId={input.OperationId.Value:D}";
                using var response = input.Method == "face"
                    ? await client.PostAsJsonAsync("Face/FaceAdd", new { UserId = input.Identifier.ToString(), input.ImageData })
                    : await client.PostAsync(veinPath, null);
                response.EnsureSuccessStatusCode();
                var result = await response.Content.ReadFromJsonAsync<DeviceEnrollmentResult>(JsonOptions);
                var success = input.Method == "face" ? result?.Errno == 0
                    : result?.Success == true && result.FingerId == input.Identifier && result.CompletedSamples == 6;
                if (!success)
                    throw new UserFriendlyException($"录入失败：{(result?.Msg ?? "设备未确认成功").TrimEnd('。', ' ', '.')}。编号已保留，请为同一人员重试。");
            }
            catch (HttpRequestException)
            {
                throw new UserFriendlyException("无法确认设备录入结果，请检查识别服务连接及日志；编号已保留，尚未启用登录。");
            }
            catch (OperationCanceledException)
            {
                throw new UserFriendlyException("设备录入响应超时，请先核查设备结果；编号已保留，尚未启用登录。");
            }
            catch (JsonException)
            {
                throw new UserFriendlyException("设备录入响应格式异常，请核查服务版本；编号已保留，尚未启用登录。");
            }
        }

        /// <summary>读取两类录入接口的成功标记，不接收或保存生物特征模板。</summary>
        private sealed class DeviceEnrollmentResult
        {
            /// <summary>供 JSON 反序列化创建结果。</summary>
            public DeviceEnrollmentResult() { }
            /// <summary>人脸业务码，只有明确的 0 表示成功。</summary>
            public int? Errno { get; set; }
            /// <summary>指静脉成功标记。</summary>
            public bool Success { get; set; }
            /// <summary>设备实际写入的模板编号。</summary>
            public int? FingerId { get; set; }
            /// <summary>指静脉完成的采集次数，成功时必须为 6。</summary>
            public int CompletedSamples { get; set; }
            /// <summary>设备返回的结果说明。</summary>
            public string Msg { get; set; }
        }
    }
}
